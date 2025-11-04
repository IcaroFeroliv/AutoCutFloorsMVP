using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoCutFloorsMVP.Utils;

namespace AutoCutFloorsMVP.Core
{
    public class IntersectService
    {
        private readonly Document _doc;
        public double TolMm { get; }
        public double ClearMm { get; }
        public bool AllowBBox { get; }
        public double MaxAltMm { get; }
        public double MaxLargMm { get; }

        public IntersectService(Document doc, double tolMm, double clearMm, bool allowBBox, double maxAltMm, double maxLargMm)
        {
            _doc = doc;
            TolMm = tolMm;
            ClearMm = clearMm;
            AllowBBox = allowBBox;
            MaxAltMm = maxAltMm;
            MaxLargMm = maxLargMm;
        }

        public enum HostKind { Floor, Wall, Railing }

        public class Candidate
        {
            public int Index { get; set; }
            public string HostLevel { get; set; }
            public int HostId { get; set; }
            public string LinkName { get; set; }
            public string LinkRef { get; set; }
            public string Method { get; set; }
            public double WidthMm { get; set; }
            public double HeightMm { get; set; }
            public double ClearanceMM { get; set; }
            public string OpenMethod { get; set; }
            public string Status { get; set; }
            public string Message { get; set; }

            public Element HostElement { get; set; }
            public HostKind Kind { get; set; }

            public XYZ P1 { get; set; }
            public XYZ P2 { get; set; }
            public Outline OutlineFeet { get; set; }
            public string SignatureHint { get; set; }
        }

        public IList<Candidate> FindIntersections(IList<HostCollector.HostItem> hosts, LinkReader.LinkData linkData)
        {
            var res = new List<Candidate>();
            var opts = new Options { ComputeReferences = false, DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = false };

            double clearFt = UnitConv.ToFeet(ClearMm);
            double tolFt = UnitConv.ToFeet(TolMm);

            foreach (var host in hosts)
            {
                var hostElem = host.Element;
                var hostLevel = host.Level;

                var hostSolid = GeometryUtils.GetElementSolid(hostElem, opts);
                if (hostSolid == null || hostSolid.Volume < 1e-6) continue;

                var hbbx = GeometryUtils.ComputeBBox(hostSolid);
                var hOutline = new Outline(hbbx.Min, hbbx.Max);

                foreach (var le in linkData.Elements)
                {
                    if (!GeometryUtils.OutlineIntersects(hOutline, le.BBox))
                        continue;

                    BoundingBoxXYZ cutBbox;
                    string method;

                    if (le.Solid != null)
                    {
                        if (!GeometryUtils.SolidsIntersectWithinTolerance(hostSolid, le.Solid, tolFt))
                            continue;

                        var inter = GeometryUtils.TryIntersectSolids(hostSolid, le.Solid);
                        if (inter == null || inter.Volume < 1e-6) continue;

                        cutBbox = GeometryUtils.ComputeBBox(inter);
                        method = "Solid";
                    }
                    else
                    {
                        if (!AllowBBox) continue;
                        cutBbox = GeometryUtils.InflateBBox(le.BBox, clearFt);
                        method = "BBox";
                    }

                    // Dimensões e pontos
                    double widthMm, heightMm;
                    XYZ p1World, p2World;

                    if (host.Kind == HostCollector.HostKind.Floor)
                    {
                        var rect = GeometryUtils.RectFromBBoxXY(cutBbox, extraInflate: clearFt);
                        widthMm = UnitConv.ToMm(System.Math.Abs(rect.Item2.X - rect.Item1.X));
                        heightMm = UnitConv.ToMm(System.Math.Abs(rect.Item2.Y - rect.Item1.Y));
                        double z;
                        if (hostLevel != null)
                        {
                            z = hostLevel.Elevation;
                        }
                        else
                        {
                            var bbHost = hostElem.get_BoundingBox(null);
                            if (bbHost != null)
                                z = (bbHost.Min.Z + bbHost.Max.Z) * 0.5; // usa centro geométrico do piso
                            else
                                z = 0.0; // fallback
                        }

                        p1World = new XYZ(rect.Item1.X, rect.Item1.Y, z);
                        p2World = new XYZ(rect.Item2.X, rect.Item2.Y, z);
                    }
                    else
                    {
                        // Parede OU Guarda-corpos: retângulo no plano central (X,Z locais)
                        var t = GeometryUtils.GetCurveBasedLocalTransform(hostElem); // local->world
                        var inv = t.Inverse;

                        var min = inv.OfPoint(cutBbox.Min);
                        var max = inv.OfPoint(cutBbox.Max);

                        double xMin = System.Math.Min(min.X, max.X) - clearFt;
                        double xMax = System.Math.Max(min.X, max.X) + clearFt;
                        double zMin = System.Math.Min(min.Z, max.Z) - clearFt;
                        double zMax = System.Math.Max(min.Z, max.Z) + clearFt;

                        var p1Local = new XYZ(xMin, 0, zMin);
                        var p2Local = new XYZ(xMax, 0, zMax);

                        p1World = t.OfPoint(p1Local);
                        p2World = t.OfPoint(p2Local);

                        widthMm = UnitConv.ToMm(System.Math.Abs(xMax - xMin));
                        heightMm = UnitConv.ToMm(System.Math.Abs(zMax - zMin));
                    }

                    res.Add(new Candidate
                    {
                        HostElement = hostElem,
                        Kind = host.Kind == HostCollector.HostKind.Floor ? HostKind.Floor :
                               host.Kind == HostCollector.HostKind.Wall ? HostKind.Wall : HostKind.Railing,
                        HostId = hostElem.Id.IntegerValue,
                        HostLevel = hostLevel?.Name ?? "",
                        LinkName = linkData.LinkName,
                        LinkRef = le.RefString,
                        Method = method,
                        WidthMm = System.Math.Round(widthMm, 1),
                        HeightMm = System.Math.Round(heightMm, 1),
                        ClearanceMM = ClearMm,
                        P1 = p1World,
                        P2 = p2World,
                        OutlineFeet = hOutline
                    });
                }
            }
            return res;
        }
    }
}
