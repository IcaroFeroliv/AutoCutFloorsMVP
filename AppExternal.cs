using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;
using Autodesk.Revit.DB;

namespace AutoCutFloorsMVP
{
    public class AppExternal : IExternalApplication
    {
        private const string TabName = "AutoCuts MVP";
        private const string PanelName = "Aberturas em Pisos";

        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                try { application.CreateRibbonTab(TabName); } catch { }

                var panel = GetOrCreatePanel(application, TabName, PanelName);

                var img = ToBitmapSource(DrawIconBitmap());
                var imgLarge = img;

                var dryBtnData = new PushButtonData(
                    "AutoCuts_DryRun",
                    "Dry-Run (CSV)",
                    Assembly.GetExecutingAssembly().Location,
                    "AutoCutFloorsMVP.CmdRunDry")
                {
                    ToolTip = "Executa varredura e gera CSV no Desktop sem criar aberturas.",
                    LongDescription = "Seleciona um Revit Link, define folga/tolerância e gera relatório.",
                    Image = img,
                    LargeImage = imgLarge
                };

                var applyBtnData = new PushButtonData(
                    "AutoCuts_Apply",
                    "Aplicar",
                    Assembly.GetExecutingAssembly().Location,
                    "AutoCutFloorsMVP.CmdRunApply")
                {
                    ToolTip = "Cria aberturas em pisos do host com base nas interferências detectadas.",
                    LongDescription = "Usa Opening (nativo) ou Família Void.",
                    Image = img,
                    LargeImage = imgLarge
                };

                panel.AddItem(dryBtnData);
                panel.AddItem(applyBtnData);

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("AutoCuts MVP", "Falha ao iniciar: " + ex.Message);
                return Result.Failed;
            }
        }

        public Result OnShutdown(UIControlledApplication application) => Result.Succeeded;

        private RibbonPanel GetOrCreatePanel(UIControlledApplication app, string tab, string name)
        {
            foreach (var p in app.GetRibbonPanels(tab))
                if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return p;
            return app.CreateRibbonPanel(tab, name);
        }

        private static System.Windows.Media.ImageSource ToBitmapSource(Bitmap bmp)
        {
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                ms.Position = 0;
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = ms;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
        }

        private static Bitmap DrawIconBitmap()
        {
            var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(System.Drawing.Color.White);
                using (var pen = new Pen(System.Drawing.Color.Black, 2))
                using (var brush = new SolidBrush(System.Drawing.Color.LightGray))
                {
                    g.FillRectangle(brush, 4, 18, 24, 8);
                    g.DrawRectangle(pen, 4, 18, 24, 8);

                    using (var pen2 = new Pen(System.Drawing.Color.Red, 2))
                    {
                        g.DrawRectangle(pen2, 10, 20, 12, 4);
                    }

                    using (var pen3 = new Pen(System.Drawing.Color.RoyalBlue, 2))
                    {
                        g.DrawLine(pen3, 8, 6, 24, 26);
                    }
                }
            }
            return bmp;
        }
    }
}
