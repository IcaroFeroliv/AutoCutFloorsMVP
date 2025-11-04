using AutoCutFloorsMVP.Utils;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace AutoCutFloorsMVP.Core
{
    public class OpeningsService
    {
        private readonly Document _doc;
        private readonly bool _useVoidFamily;

        public OpeningsService(Document doc, bool useVoidFamily)
        {
            _doc = doc;
            _useVoidFamily = useVoidFamily;
        }

        public class ResultCreate
        {
            public bool Succeeded { get; set; }
            public string Message { get; set; }
        }

        private static FamilySymbol _cachedVoidSymbol;
        private const string VOID_FAMILY_NAME = "Opening_Rect_FaceBased";
        private const string VOID_TYPE_NAME = "Default";

        private class SimpleFamilyLoadOptions : IFamilyLoadOptions
        {
            public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
            {
                overwriteParameterValues = true;
                return true;
            }
            public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse,
                out FamilySource source, out bool overwriteParameterValues)
            {
                source = FamilySource.Family;
                overwriteParameterValues = true;
                return true;
            }
        }

        private FamilySymbol EnsureVoidSymbol()
        {
            if (_cachedVoidSymbol != null && _cachedVoidSymbol.Document == _doc)
                return _cachedVoidSymbol;

            var fam = FindFamily(VOID_FAMILY_NAME);
            if (fam == null)
            {
                var path = TryResolveVoidFamilyPath();
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    try
                    {
                        if (_doc.LoadFamily(path, new SimpleFamilyLoadOptions(), out var loadedFam))
                            fam = loadedFam;
                    }
                    catch { }
                }
                if (fam == null) return null;
            }

            var sym = FindSymbol(fam, VOID_TYPE_NAME) ?? GetFirstSymbol(fam);
            if (sym == null) return null;

            if (!sym.IsActive)
            {
                try { sym.Activate(); } catch { }
            }

            _cachedVoidSymbol = sym;
            return sym;
        }

        private string TryResolveVoidFamilyPath()
        {
            var asm = Assembly.GetExecutingAssembly().Location;
            var addinDir = Path.GetDirectoryName(asm) ?? "";

            var p1 = Path.Combine(addinDir, $"{VOID_FAMILY_NAME}.rfa");
            var pData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            var p2 = Path.Combine(pData, "Autodesk", "Revit", "Addins", "2024", "AutoCutsMVP", "Families", $"{VOID_FAMILY_NAME}.rfa");
            var p3 = Path.Combine(addinDir, "Families", $"{VOID_FAMILY_NAME}.rfa");

            foreach (var p in new[] { p1, p2, p3 })
                if (File.Exists(p)) return p;
            return null;
        }

        // ==========================================================
        // =============== CRIAÇÃO DAS ABERTURAS ====================
        // ==========================================================
        public ResultCreate TryCreate(IntersectService.Candidate c, string signature)
        {
            try
            {
                // ====== PAREDE (versão nativa, sem família) ======
                if (c.Kind == IntersectService.HostKind.Wall)
                {
                    var wall = (Wall)c.HostElement;

                    // 1) Face planar vertical “oficial” + Reference
                    if (!GeometryUtils.TryGetVerticalPlanarFaceRef(wall, out var pf, out var faceRef) || pf == null)
                        return new ResultCreate { Succeeded = false, Message = "Parede sem PlanarFace vertical válida." };

                    // 2) Centro do recorte projetado no plano da face
                    var centerGuess = (c.P1 + c.P2) * 0.5;
                    var centerOnFace = GeometryUtils.ProjectToFace(pf, centerGuess);

                    // 3) Largura/altura em feet
                    double widthFt = UnitConv.ToFeet(c.WidthMm);
                    double heightFt = UnitConv.ToFeet(c.HeightMm);

                    // 4) Monte cantos no plano da face (e garanta coplanaridade)
                    var (p1Raw, p2Raw) = BuildWallRectOnFace(pf, centerOnFace, widthFt, heightFt);
                    var p1 = GeometryUtils.ProjectToFace(pf, p1Raw);
                    var p2 = GeometryUtils.ProjectToFace(pf, p2Raw);

                    // Proteção: se por arredondamento p1≈p2, empurre um pouquinho no plano
                    if (p1.DistanceTo(p2) < 1e-8)
                    {
                        var axis = (Math.Abs(pf.XVector.Z) < Math.Abs(pf.YVector.Z) ? pf.XVector : pf.YVector).Normalize();
                        p2 = p2 + axis * UnitConv.ToFeet(1.0); // 1 mm só para garantir não degenerar
                    }

                    // 5) Desunir e regenerar (substitui o “tempo” que o TaskDialog dava)
                    try { UnjoinAll(_doc, wall); } catch { }
                    _doc.Regenerate();

                    // (opcional) “nudge” para forçar atualização em modelos teimosos
                    // try {
                    //     var n = pf.FaceNormal; if (n != null && !n.IsZeroLength())
                    //     {
                    //         var d = n.Normalize() * UnitConv.ToFeet(1.0); // 1 mm
                    //         ElementTransformUtils.MoveElement(_doc, wall.Id,  d);
                    //         _doc.Regenerate();
                    //         ElementTransformUtils.MoveElement(_doc, wall.Id, -d);
                    //         _doc.Regenerate();
                    //     }
                    // } catch {}

                    // Garanta que a geometria (p1/p2 no plano) está “queimada” antes do corte
                    _doc.Regenerate();

                    // 6) Chamada nativa
                    Opening opening = null;
                    try
                    {
                        opening = _doc.Create.NewOpening(wall, p1, p2);
                    }
                    catch (Exception ex)
                    {
                        return new ResultCreate { Succeeded = false, Message = "NewOpening(Wall) falhou: " + ex.Message };
                    }

                    if (opening == null)
                    {
                        return new ResultCreate
                        {
                            Succeeded = false,
                            Message = "NewOpening(Wall) retornou null (pontos fora do plano/face inválida/parede ainda unida)."
                        };
                    }

                    _doc.Regenerate(); // finalize o corte

                    GeometryUtils.SetComments(opening, signature);
                    c.OpenMethod = "NativeWall";
                    return new ResultCreate { Succeeded = true, Message = "Abertura de parede (nativa) OK" };
                }



                // ===== GUARDA-CORPO =====
                if (c.Kind == IntersectService.HostKind.Railing)
                {
                    var sym = EnsureVoidSymbol();
                    if (sym == null)
                        return new ResultCreate { Succeeded = false, Message = $"Família '{VOID_FAMILY_NAME}' não encontrada." };

                    if (!GeometryUtils.TryGetVerticalPlanarFaceRef(c.HostElement, out var pf, out var faceRef))
                        return new ResultCreate { Succeeded = false, Message = "Sem PlanarFace vertical válida (railing)." };

                    var origin = GeometryUtils.ProjectToFace(pf, (c.P1 + c.P2) * 0.5);
                    var fi = CreateFaceBasedInstance(faceRef, c.HostElement, sym, origin);
                    if (fi == null)
                        return new ResultCreate { Succeeded = false, Message = "Falha ao instanciar família void (railing)." };

                    SetParamIfExists(fi, "ALT", UnitConv.ToFeet(c.HeightMm));
                    SetParamIfExists(fi, "LARG", UnitConv.ToFeet(c.WidthMm));

                    // 🔹 define profundidade mínima
                    SetDepthParamIfAny(fi, UnitConv.ToFeet(500.0));

                    // ✅ Apenas 1 Regenerate após criação e parâmetros
                    _doc.Regenerate();

                    // tenta o corte
                    bool cutOk = false;
                    try
                    {
                        InstanceVoidCutUtils.AddInstanceVoidCut(_doc, c.HostElement, fi);
                        _doc.Regenerate();
                        cutOk = true;
                    }
                    catch (Exception ex)
                    {
                        return new ResultCreate
                        {
                            Succeeded = false,
                            Message = $"Falha no corte: {ex.Message}"
                        };
                    }

                    GeometryUtils.SetComments(fi, signature);
                    c.OpenMethod = "Void";
                    return new ResultCreate { Succeeded = cutOk, Message = "Void Railing OK" };
                }

                // ===== PISO =====
                else
                {
                    if (_useVoidFamily)
                    {
                        var fam = FindFamily(VOID_FAMILY_NAME);
                        if (fam == null)
                            return new ResultCreate { Succeeded = false, Message = $"Família '{VOID_FAMILY_NAME}' não encontrada." };

                        var sym = FindSymbol(fam, VOID_TYPE_NAME) ?? GetFirstSymbol(fam);
                        if (sym == null)
                            return new ResultCreate { Succeeded = false, Message = "Tipo 'Default' não encontrado na família." };
                        if (!sym.IsActive) sym.Activate();

                        var topFaceRef = GeometryUtils.GetTopFaceReference((Floor)c.HostElement as Floor);
                        if (topFaceRef == null)
                            return new ResultCreate { Succeeded = false, Message = "Não foi possível obter a face superior do piso." };

                        PlanarFace topPf = null;
                        try { topPf = c.HostElement.GetGeometryObjectFromReference(topFaceRef) as PlanarFace; } catch { }

                        var origin = topPf != null ? GeometryUtils.ProjectToFace(topPf, (c.P1 + c.P2) * 0.5) : (c.P1 + c.P2) * 0.5;
                        var fi = CreateFaceBasedInstance(topFaceRef, c.HostElement, sym, origin);
                        if (fi == null)
                            return new ResultCreate { Succeeded = false, Message = "Falha ao instanciar família void (piso)." };

                        SetParamIfExists(fi, "ALT", UnitConv.ToFeet(c.HeightMm));
                        SetParamIfExists(fi, "LARG", UnitConv.ToFeet(c.WidthMm));

                        // ✅ uma única regeneração
                        _doc.Regenerate();

                        try
                        {
                            var n = (topPf?.FaceNormal ?? XYZ.BasisZ).Normalize();
                            ElementTransformUtils.MoveElement(_doc, fi.Id, -n * UnitConv.ToFeet(1.0));
                        }
                        catch { }

                        bool cutOk = false;
                        try
                        {
                            InstanceVoidCutUtils.AddInstanceVoidCut(_doc, c.HostElement, fi);
                            _doc.Regenerate();
                            cutOk = true;
                        }
                        catch { }

                        if (!cutOk)
                            return new ResultCreate
                            {
                                Succeeded = false,
                                Message = "Instância inserida, mas não cortou (piso)."
                            };

                        GeometryUtils.SetComments(fi, signature);
                        c.OpenMethod = "Void";
                        return new ResultCreate { Succeeded = true, Message = "Void Piso OK" };
                    }
                    else
                    {
                        var corners = GeometryUtils.RectToCurveArray(c.P1, c.P2);
                        var opening = _doc.Create.NewOpening((Floor)c.HostElement, corners, true);
                        if (opening == null)
                            return new ResultCreate { Succeeded = false, Message = "NewOpening(Floor) retornou null." };
                        GeometryUtils.SetComments(opening, signature);
                        c.OpenMethod = "Native";
                        return new ResultCreate { Succeeded = true, Message = "Opening Piso OK" };
                    }
                }
            }
            catch (Exception ex)
            {
                return new ResultCreate { Succeeded = false, Message = ex.Message };
            }
        }

        // ==========================================================
        // ===================== HELPERS ============================
        // ==========================================================
        private Family FindFamily(string name) =>
            new FilteredElementCollector(_doc)
                .OfClass(typeof(Family))
                .Cast<Family>()
                .FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        private FamilySymbol FindSymbol(Family fam, string symName)
        {
            foreach (ElementId id in fam.GetFamilySymbolIds())
            {
                var s = _doc.GetElement(id) as FamilySymbol;
                if (s != null && s.Name.Equals(symName, StringComparison.OrdinalIgnoreCase))
                    return s;
            }
            return null;
        }

        private FamilySymbol GetFirstSymbol(Family fam)
        {
            var id = fam.GetFamilySymbolIds().FirstOrDefault();
            return id == null ? null : _doc.GetElement(id) as FamilySymbol;
        }

        private void SetParamIfExists(Element e, string pname, double val)
        {
            var p = e.LookupParameter(pname);
            if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Double)
                p.Set(val);
        }

        private FamilyInstance CreateFaceBasedInstance(Reference faceRef, Element host, FamilySymbol sym, XYZ origin)
        {
            if (faceRef == null || sym == null) return null;

            // 1) Simbolo ativo
            if (!sym.IsActive)
            {
                try { sym.Activate(); } catch { }
            }

            // 2) Direção no PLANO da face (não paralela ao normal)
            XYZ refDir = XYZ.BasisZ;
            try
            {
                var pf = (host ?? _doc.GetElement(faceRef.ElementId))?
                         .GetGeometryObjectFromReference(faceRef) as PlanarFace;

                if (pf != null)
                {
                    var n = pf.FaceNormal.Normalize();
                    refDir = (Math.Abs(n.Z) > 0.9) ? XYZ.BasisX : XYZ.BasisZ; // horizontal? usa X; vertical? usa Z
                }
            }
            catch { }

            var creator = _doc.Create;
            var t = creator.GetType();

            // try 1: (Reference, XYZ, XYZ, FamilySymbol)
            try
            {
                var m = t.GetMethod(
                    "NewFamilyInstance",
                    BindingFlags.Instance | BindingFlags.Public,
                    binder: null,
                    types: new[] { typeof(Reference), typeof(XYZ), typeof(XYZ), typeof(FamilySymbol) },
                    modifiers: null);

                if (m != null)
                {
                    var fi = m.Invoke(creator, new object[] { faceRef, origin, refDir, sym }) as FamilyInstance;
                    if (fi != null) return fi;
                }
            }
            catch { /* segue para os próximos */ }

            // try 2: (Reference, XYZ, XYZ, Element, StructuralType)
            try
            {
                var m = t.GetMethod(
                    "NewFamilyInstance",
                    BindingFlags.Instance | BindingFlags.Public,
                    binder: null,
                    types: new[] { typeof(Reference), typeof(XYZ), typeof(XYZ), typeof(Element), typeof(Autodesk.Revit.DB.Structure.StructuralType) },
                    modifiers: null);

                if (m != null)
                {
                    var fi = m.Invoke(creator, new object[] { faceRef, origin, refDir, host, Autodesk.Revit.DB.Structure.StructuralType.NonStructural }) as FamilyInstance;
                    if (fi != null)
                    {
                        // força o tipo correto se vier outro da mesma família
                        if (fi.Symbol?.Id != sym.Id && fi.Symbol?.Family?.Id == sym.Family?.Id)
                        {
                            try { fi.Symbol = sym; } catch { }
                        }
                        return fi;
                    }
                }
            }
            catch { }

            // try 3: (Reference, XYZ, XYZ, Element, FamilySymbol)
            try
            {
                var m = t.GetMethod(
                    "NewFamilyInstance",
                    BindingFlags.Instance | BindingFlags.Public,
                    binder: null,
                    types: new[] { typeof(Reference), typeof(XYZ), typeof(XYZ), typeof(Element), typeof(FamilySymbol) },
                    modifiers: null);

                if (m != null)
                {
                    var fi = m.Invoke(creator, new object[] { faceRef, origin, refDir, host, sym }) as FamilyInstance;
                    if (fi != null) return fi;
                }
            }
            catch { }

            // try 4: (Reference, XYZ, XYZ, FamilySymbol, Element)
            try
            {
                var m = t.GetMethod(
                    "NewFamilyInstance",
                    BindingFlags.Instance | BindingFlags.Public,
                    binder: null,
                    types: new[] { typeof(Reference), typeof(XYZ), typeof(XYZ), typeof(FamilySymbol), typeof(Element) },
                    modifiers: null);

                if (m != null)
                {
                    var fi = m.Invoke(creator, new object[] { faceRef, origin, refDir, sym, host }) as FamilyInstance;
                    if (fi != null) return fi;
                }
            }
            catch { }

            return null;
        }


        public static void UnjoinAll(Document doc, Element host)
        {
            try
            {
                var joined = JoinGeometryUtils.GetJoinedElements(doc, host);
                if (joined == null || joined.Count == 0) return;

                foreach (var otherId in joined)
                {
                    try
                    {
                        var other = doc.GetElement(otherId);
                        if (other != null && JoinGeometryUtils.AreElementsJoined(doc, host, other))
                            JoinGeometryUtils.UnjoinGeometry(doc, host, other);
                    }
                    catch { }
                }

                if (host is Wall w)
                {
                    try { WallUtils.DisallowWallJoinAtEnd(w, 0); } catch { }
                    try { WallUtils.DisallowWallJoinAtEnd(w, 1); } catch { }
                }
            }
            catch { }
        }

        private void SetDepthParamIfAny(Element inst, double depthFeet)
        {
            foreach (var name in new[] { "PROF", "PROFUNDIDADE", "DEPTH", "ESP", "D" })
            {
                var p = inst.LookupParameter(name);
                if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Double)
                {
                    p.Set(depthFeet);
                    return;
                }
            }
        }

        private static (XYZ p1, XYZ p2) BuildWallRectOnFace(PlanarFace pf, XYZ center, double widthFt, double heightFt)
        {
            XYZ vx = pf.XVector;
            XYZ vy = pf.YVector;
            XYZ horiz = Math.Abs(vx.Z) < Math.Abs(vy.Z) ? vx : vy;
            XYZ vert = Math.Abs(vx.Z) < Math.Abs(vy.Z) ? vy : vx;

            horiz = horiz.Normalize();
            vert = vert.Normalize();

            double hx = widthFt * 0.5;
            double hy = heightFt * 0.5;

            XYZ p1 = center - horiz * hx - vert * hy;
            XYZ p2 = center + horiz * hx + vert * hy;
            return (p1, p2);
        }
    }
}
