using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls; // Controls
using Autodesk.Revit.UI;
using Autodesk.Revit.DB;
using AutoCutFloorsMVP.Core;
using AutoCutFloorsMVP.Utils;

namespace AutoCutFloorsMVP.UI
{
    /// <summary>
    /// Janela principal do MVP (com seleção de categoria do host).
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly UIDocument _uidoc;
        private readonly Document _doc;
        private readonly bool _isApplyMode;

        private IList<RevitLinkInstance> _links = new List<RevitLinkInstance>();
        private IList<Level> _levels = new List<Level>();

        public MainWindow(ExternalCommandData cdata, bool isApplyMode)
        {
            InitializeComponent();
            Owner = UIApplicationEx.TryGetMainWindow();

            _uidoc = cdata.Application.ActiveUIDocument;
            _doc = _uidoc.Document;
            _isApplyMode = isApplyMode;

            btnApply.IsEnabled = isApplyMode;
            Title += _isApplyMode ? "  |  Modo: APLICAR" : "  |  Modo: DRY-RUN";

            LoadLinks();
            LoadLevels();

            // Garante estado inicial do combo de escopo
            Loaded += (s, e) => cmbScope_SelectionChanged(cmbScope, null);
        }

        #region Carregamento básico

        private void LoadLinks()
        {
            _links = new FilteredElementCollector(_doc)
                .OfClass(typeof(RevitLinkInstance))
                .Cast<RevitLinkInstance>()
                .Where(l => l.GetLinkDocument() != null)
                .OrderBy(l => l.Name)
                .ToList();

            cmbLinks.ItemsSource = _links
                .Select(l => new { Id = l.Id.IntegerValue, Name = l.Name })
                .ToList();

            if (_links.Any()) cmbLinks.SelectedIndex = 0;
        }

        private void LoadLevels()
        {
            _levels = new FilteredElementCollector(_doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .ToList();

            cmbLevels.ItemsSource = _levels;
        }

        #endregion

        /// <summary>
        /// Lê os inputs da UI e valida. Agora retorna também o HostKind.
        /// </summary>
        private bool TryGetInputs(
            out RevitLinkInstance link,
            out Level level,                    
            out double clearMm,
            out double tolMm,
            out double maxAltMm,
            out double maxLargMm,
            out bool allowBBox,
            out bool useVoid,
            out HostCollector.HostKind hostKind)
        {
            link = null; level = null;
            clearMm = tolMm = maxAltMm = maxLargMm = 0;
            allowBBox = useVoid = false;
            hostKind = HostCollector.HostKind.Floor;

            if (cmbLinks.SelectedItem == null)
            {
                MessageBox.Show("Selecione um Revit Link.", "AutoCuts MVP",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            var selected = cmbLinks.SelectedItem.GetType().GetProperty("Id")?.GetValue(cmbLinks.SelectedItem);
            int idInt = Convert.ToInt32(selected);
            link = _links.First(l => l.Id.IntegerValue == idInt);

            bool byLevel = cmbScope != null && cmbScope.SelectedIndex == 1; // 0=Todos, 1=Por nível
            if (byLevel)
            {
                if (cmbLevels.SelectedItem == null)
                {
                    MessageBox.Show("Selecione um nível para o escopo.", "AutoCuts MVP",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return false;
                }
                level = (Level)cmbLevels.SelectedItem;

                if (cmbLevels.SelectedIndex <= 0)
                    level = null;                                   // ← ESSENCIAL
                else
                    level = cmbLevels.SelectedItem as Level;

            }



            if (!double.TryParse(txtClearance.Text, out clearMm) || clearMm <= 0)
            {
                MessageBox.Show("Informe um valor numérico válido para Clearance (mm) > 0.", "AutoCuts MVP",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (!double.TryParse(txtTolerance.Text, out tolMm) || tolMm < 0.0)
            {
                MessageBox.Show("Informe um valor numérico válido para Tolerância (mm).", "AutoCuts MVP",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (!double.TryParse(txtMaxAlt.Text, out maxAltMm) || maxAltMm <= 0)
            {
                MessageBox.Show("Informe MaxAlt (mm) > 0.", "AutoCuts MVP",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (!double.TryParse(txtMaxLarg.Text, out maxLargMm) || maxLargMm <= 0)
            {
                MessageBox.Show("Informe MaxLarg (mm) > 0.", "AutoCuts MVP",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            allowBBox = chkAllowBBox.IsChecked == true;
            useVoid = chkUseVoidFamily.IsChecked == true;

            // Categoria do Host
            hostKind = HostCollector.HostKind.Floor;
            var hkIdx = (cmbHostKind?.SelectedIndex) ?? 0;
            if (hkIdx == 1) hostKind = HostCollector.HostKind.Wall;
            else if (hkIdx == 2) hostKind = HostCollector.HostKind.Railing;

            return true;
        }

        /// <summary>
        /// Pipeline principal: coleta hosts (da categoria escolhida), varre o link, detecta interseções e aplica (ou só loga).
        /// </summary>
        private void Run(bool apply)
        {
            try
            {
                if (!TryGetInputs(out var link, out var level,
                                  out double clearMm, out double tolMm,
                                  out double maxAltMm, out double maxLargMm,
                                  out bool allowBBox, out bool useVoid,
                                  out HostCollector.HostKind hostKind))
                    return;

                // Hosts APENAS da categoria selecionada
                var hosts = HostCollector.Collect(_doc, level, hostKind);

                // Lê todo o vínculo (com sólidos ou BBox para meshes)
                var linkData = LinkReader.ReadAll(link, tolMm);

                // Interseções
                var service = new IntersectService(_doc, tolMm, clearMm, allowBBox, maxAltMm, maxLargMm);
                var candidates = service.FindIntersections(hosts, linkData);

                lblCandidates.Text = candidates.Count.ToString();

                var idem = new Idempotency(_doc, tolMm);
                var report = new Reporting();

                int applied = 0, ignored = 0;

                // Forçar Void para categorias problemáticas com abertura nativa
                if ((hostKind == HostCollector.HostKind.Wall || hostKind == HostCollector.HostKind.Railing) && !useVoid)
                    useVoid = true;

                using (var tg = new TransactionGroup(_doc, "AutoCuts MVP - Aberturas"))
                {
                    if (apply) tg.Start();

                    using (var t = apply ? new Transaction(_doc, "Criar aberturas") : null)
                    {
                        if (apply)
                        {
                            // Configure o FailureHandlingOptions antes do Start()
                            var fh = t.GetFailureHandlingOptions();
                            fh.SetClearAfterRollback(true);
                            fh.SetFailuresPreprocessor(new AutoCutFloorsMVP.Utils.AutoDisjoinFailurePreprocessor());
                            fh.SetForcedModalHandling(true);
                            t.SetFailureHandlingOptions(fh);

                            t.Start();
                        }

                        var opener = new OpeningsService(_doc, useVoid);
                        int idx = 1;

                        // ============================================
                        //  DESUNIR CADA PAREDE UMA ÚNICA VEZ (BATCH)
                        // ============================================
                        if (apply && candidates != null && candidates.Count > 0)
                        {
                            var wallIds = candidates
                                .Where(c => c.Kind == IntersectService.HostKind.Wall && c.HostElement != null)
                                .Select(c => c.HostElement.Id)
                                .Distinct()
                                .ToList();

                            foreach (var wid in wallIds)
                            {
                                try
                                {
                                    var w = _doc.GetElement(wid) as Wall;
                                    if (w != null)
                                        OpeningsService.UnjoinAll(_doc, w);
                                }
                                catch { /* ignora e segue */ }
                            }

                            // Uma única regeneração após o lote de desuniões
                            _doc.Regenerate();
                        }

                        // ============================================
                        //  LOOP DE CRIAÇÃO DAS ABERTURAS
                        // ============================================
                        foreach (var c in candidates)
                        {
                            // Limites máximos: capar ao invés de ignorar
                            bool capped = false;
                            if (c.WidthMm > service.MaxLargMm)
                            {
                                c.WidthMm = service.MaxLargMm;
                                capped = true;
                            }
                            if (c.HeightMm > service.MaxAltMm)
                            {
                                c.HeightMm = service.MaxAltMm;
                                capped = true;
                            }
                            if (capped)
                            {
                                c.Message = string.IsNullOrEmpty(c.Message)
                                    ? "Capped to max limits"
                                    : (c.Message + " | Capped to max limits");
                            }

                            // Regra: Railing só com Void
                            if (c.Kind == IntersectService.HostKind.Railing && !useVoid)
                            {
                                c.Status = "Ignored";
                                c.Message = "Railing requires Void family (no native opening)";
                                c.Index = idx++;
                                ignored++;
                                report.Add(c);
                                continue;
                            }

                            // Assinatura / idempotência
                            var signature = idem.BuildSignature(c);
                            if (apply && idem.ExistsSimilarOpening(signature, c, out string why))
                            {
                                c.Status = "Ignored";
                                c.Message = "Already exists ~ " + why;
                                c.Index = idx++;
                                ignored++;
                                report.Add(c);
                                continue;
                            }

                            if (apply)
                            {
                                // Cada item em sua SubTransaction
                                using (var st = new SubTransaction(_doc))
                                {
                                    try
                                    {
                                        st.Start();

                                        var r = opener.TryCreate(c, signature);

                                        if (r.Succeeded)
                                        {
                                            c.Status = "Applied";
                                            c.Message = r.Message ?? "OK";
                                            applied++;
                                            st.Commit();
                                        }
                                        else
                                        {
                                            c.Status = "Ignored";
                                            c.Message = r.Message ?? "Failed";
                                            ignored++;
                                            st.RollBack();
                                        }

                                        // Regenerar levemente apenas após paredes (garante corte)
                                        if (c.Kind == IntersectService.HostKind.Wall)
                                            _doc.Regenerate();
                                    }
                                    catch (Exception exItem)
                                    {
                                        try { st.RollBack(); } catch { }
                                        c.Status = "Ignored";
                                        c.Message = "Exception: " + exItem.Message;
                                        ignored++;
                                    }
                                }
                            }
                            else
                            {
                                c.Status = "Preview";
                                c.Message = "Dry-Run only";
                            }

                            c.Index = idx++;
                            report.Add(c);
                        }

                        if (apply) t.Commit();
                    }

                    if (apply) tg.Assimilate();
                }

                lblApplied.Text = applied.ToString();
                lblIgnored.Text = ignored.ToString();

                string csvPath = report.SaveCsvToDesktop();
                TaskDialog.Show("AutoCuts MVP",
                    $"Processo concluído.\n" +
                    $"Candidatos: {candidates.Count}\n" +
                    $"Aplicados: {applied}\n" +
                    $"Ignorados: {ignored}\n\n" +
                    $"CSV salvo em:\n{csvPath}");

                lvLog.ItemsSource = null;
                lvLog.ItemsSource = report.Items;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("AutoCuts MVP", "Erro: " + ex.Message);
            }
        }


        #region UI events

        private void cmbScope_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Evita NRE durante a construção
            if (!IsLoaded || cmbLevels == null || cmbScope == null) return;

            // 0 = "Todos", 1 = "Por nível"
            bool byLevel = cmbScope.SelectedIndex == 1;
            cmbLevels.IsEnabled = byLevel;

            if (!byLevel) cmbLevels.SelectedItem = null;
        }

        private void btnDryRun_Click(object sender, RoutedEventArgs e) => Run(apply: false);

        private void btnApply_Click(object sender, RoutedEventArgs e)
        {
            if (!_isApplyMode)
            {
                MessageBox.Show(
                    "Você abriu a janela pelo comando Dry-Run. Use o botão 'Aplicar' do Ribbon para aplicar cortes.",
                    "AutoCuts MVP", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            Run(apply: true);
        }

        #endregion
    }

    internal static class UIApplicationEx
    {
        public static Window TryGetMainWindow()
        {
            // Retorna null com segurança para deixar o WPF decidir o owner padrão.
            return null;
        }
    }
}
