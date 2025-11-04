using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using AutoCutFloorsMVP.Utils;

namespace AutoCutFloorsMVP.Core
{
    public static class LinkReader
    {
        public class LinkElem
        {
            public ElementId LinkedElementId { get; set; }
            public string RefString => LinkedElementId != null && LinkedElementId.IntegerValue > 0
                ? LinkedElementId.IntegerValue.ToString()
                : GeomHashBBox;

            public Solid Solid { get; set; }
            public BoundingBoxXYZ BBox { get; set; }
            public string GeomHashBBox { get; set; }
        }

        public class LinkData
        {
            public string LinkName { get; set; }
            public Transform TotalTransform { get; set; }
            public IList<LinkElem> Elements { get; set; } = new List<LinkElem>();
        }

        public static LinkData ReadAll(RevitLinkInstance rli, double tolMm)
        {
            var ldoc = rli.GetLinkDocument();
            if (ldoc == null) throw new InvalidOperationException("Documento do vínculo não carregado.");

            var data = new LinkData
            {
                LinkName = rli.Name,
                TotalTransform = rli.GetTotalTransform()
            };

            var opts = new Options
            {
                ComputeReferences = false,
                DetailLevel = ViewDetailLevel.Fine,
                IncludeNonVisibleObjects = false
            };

            var elems = new FilteredElementCollector(ldoc)
                .WhereElementIsNotElementType()
                .ToElements();

            foreach (var e in elems)
            {
                try
                {
                    var ge = e.get_Geometry(opts);
                    if (ge == null) continue;

                    var solids = new List<Solid>();
                    var meshes = new List<Mesh>();
                    GeometryUtils.CollectGeometry(ge, solids, meshes);

                    if (solids.Count > 0)
                    {
                        var union = GeometryUtils.TryUnionSolids(solids);
                        if (union != null && union.Volume > 1e-6)
                        {
                            var ts = data.TotalTransform;
                            var xsolid = GeometryUtils.TransformSolid(union, ts);
                            if (xsolid == null) continue;
                            var bbox = GeometryUtils.ComputeBBox(xsolid);
                            data.Elements.Add(new LinkElem
                            {
                                LinkedElementId = e.Id,
                                Solid = xsolid,
                                BBox = bbox
                            });
                            continue;
                        }
                    }

                    if (meshes.Count > 0)
                    {
                        var ts = data.TotalTransform;
                        var bbox = GeometryUtils.GetTransformedBBox(meshes, ts);
                        var hash = HashUtils.HashBBox(bbox, tolMm);
                        data.Elements.Add(new LinkElem
                        {
                            LinkedElementId = e.Id,
                            Solid = null,
                            BBox = bbox,
                            GeomHashBBox = hash
                        });
                    }
                }
                catch
                {
                    // ignora elemento problemático
                }
            }

            return data;
        }
    }
}
