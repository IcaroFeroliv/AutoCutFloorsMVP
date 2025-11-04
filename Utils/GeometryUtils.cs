using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace AutoCutFloorsMVP.Utils
{
    public static class GeometryUtils
    {
        public static void CollectGeometry(GeometryElement ge, List<Solid> solids, List<Mesh> meshes)
        {
            foreach (var obj in ge)
            {
                switch (obj)
                {
                    case Solid s when s.Faces.Size > 0 && s.Volume > 1e-9:
                        solids.Add(s);
                        break;
                    case Mesh m:
                        meshes.Add(m);
                        break;
                    case GeometryInstance gi:
                        CollectGeometry(gi.GetInstanceGeometry(), solids, meshes);
                        break;
                }
            }
        }

        public static Solid GetElementSolid(Element e, Options opts)
        {
            var ge = e.get_Geometry(opts);
            if (ge == null) return null;

            var solids = new List<Solid>();
            var meshes = new List<Mesh>();
            CollectGeometry(ge, solids, meshes);

            return TryUnionSolids(solids);
        }

        public static Solid TryUnionSolids(List<Solid> solids)
        {
            if (solids == null || solids.Count == 0) return null;
            Solid acc = null;
            foreach (var s in solids)
            {
                if (s == null || s.Volume < 1e-9) continue;
                if (acc == null) { acc = s; continue; }
                try { acc = BooleanOperationsUtils.ExecuteBooleanOperation(acc, s, BooleanOperationsType.Union); }
                catch { }
            }
            return acc;
        }

        public static Solid TransformSolid(Solid s, Transform t)
        {
            try { return SolidUtils.CreateTransformed(s, t); }
            catch { return null; }
        }

        public static BoundingBoxXYZ GetTransformedBBox(IEnumerable<Mesh> meshes, Transform t)
        {
            var bb = new BoundingBoxXYZ
            {
                Min = new XYZ(double.MaxValue, double.MaxValue, double.MaxValue),
                Max = new XYZ(double.MinValue, double.MinValue, double.MinValue)
            };

            foreach (var m in meshes)
            {
                foreach (XYZ v in m.Vertices)
                {
                    var p = t.OfPoint(v);
                    bb.Min = new XYZ(Math.Min(bb.Min.X, p.X), Math.Min(bb.Min.Y, p.Y), Math.Min(bb.Min.Z, p.Z));
                    bb.Max = new XYZ(Math.Max(bb.Max.X, p.X), Math.Max(bb.Max.Y, p.Y), Math.Max(bb.Max.Z, p.Z));
                }
            }
            return bb;
        }

        public static bool OutlineIntersects(Outline hostOutline, BoundingBoxXYZ otherBbox)
        {
            if (hostOutline == null || otherBbox == null) return false;
            var o = new Outline(otherBbox.Min, otherBbox.Max);
            return hostOutline.Intersects(o, 0.0);
        }

        public static bool SolidsIntersectWithinTolerance(Solid a, Solid b, double tolFt)
        {
            try
            {
                var bb1 = ComputeBBox(a);
                var bb2 = ComputeBBox(b);
                var ol1 = new Outline(bb1.Min, bb1.Max);
                var ol2 = new Outline(bb2.Min, bb2.Max);
                if (!ol1.Intersects(ol2, tolFt)) return false;

                var inter = TryIntersectSolids(a, b);
                return inter != null && inter.Volume > 1e-6;
            }
            catch { return false; }
        }

        public static Solid TryIntersectSolids(Solid a, Solid b)
        {
            try { return BooleanOperationsUtils.ExecuteBooleanOperation(a, b, BooleanOperationsType.Intersect); }
            catch { return null; }
        }

        public static BoundingBoxXYZ InflateBBox(BoundingBoxXYZ bb, double inflateFt)
        {
            return new BoundingBoxXYZ
            {
                Min = new XYZ(bb.Min.X - inflateFt, bb.Min.Y - inflateFt, bb.Min.Z),
                Max = new XYZ(bb.Max.X + inflateFt, bb.Max.Y + inflateFt, bb.Max.Z)
            };
        }

        public static Tuple<XYZ, XYZ> RectFromBBoxXY(BoundingBoxXYZ bb, double extraInflate)
        {
            var p1 = new XYZ(bb.Min.X - extraInflate, bb.Min.Y - extraInflate, 0);
            var p2 = new XYZ(bb.Max.X + extraInflate, bb.Max.Y + extraInflate, 0);
            return Tuple.Create(p1, p2);
        }

        public static CurveArray RectToCurveArray(XYZ pMin, XYZ pMax)
        {
            var p1 = new XYZ(pMin.X, pMin.Y, pMin.Z);
            var p2 = new XYZ(pMax.X, pMin.Y, pMin.Z);
            var p3 = new XYZ(pMax.X, pMax.Y, pMin.Z);
            var p4 = new XYZ(pMin.X, pMax.Y, pMin.Z);

            var ca = new CurveArray();
            ca.Append(Line.CreateBound(p1, p2));
            ca.Append(Line.CreateBound(p2, p3));
            ca.Append(Line.CreateBound(p3, p4));
            ca.Append(Line.CreateBound(p4, p1));
            return ca;
        }

        /// <summary>BBox XYZ robusto via triangulação de faces.</summary>
        /// <summary>
        /// BBox XYZ robusto para um Solid.
        /// 1) Tenta triangulação das faces (rápido).
        /// 2) Fallback: tesselar edges se não houver malha válida.
        /// </summary>
        public static BoundingBoxXYZ ComputeBBox(Solid s)
        {
            if (s == null || s.Faces == null || s.Faces.Size == 0)
                return new BoundingBoxXYZ { Min = XYZ.Zero, Max = XYZ.Zero };

            var min = new XYZ(double.MaxValue, double.MaxValue, double.MaxValue);
            var max = new XYZ(double.MinValue, double.MinValue, double.MinValue);

            bool anyVertex = false;

            // 1) Triangulação das faces
            foreach (Face f in s.Faces)
            {
                Mesh m = null;
                try { m = f?.Triangulate(); } catch { m = null; }

                if (m == null) continue;
                try
                {
                    foreach (XYZ v in m.Vertices)
                    {
                        if (v == null) continue;
                        anyVertex = true;
                        min = new XYZ(Math.Min(min.X, v.X), Math.Min(min.Y, v.Y), Math.Min(min.Z, v.Z));
                        max = new XYZ(Math.Max(max.X, v.X), Math.Max(max.Y, v.Y), Math.Max(max.Z, v.Z));
                    }
                }
                catch
                {
                    // ignora face problemática
                }
            }

            // 2) Fallback por edges, caso nenhuma face tenha gerado vértices
            if (!anyVertex && s.Edges != null && s.Edges.Size > 0)
            {
                foreach (Edge e in s.Edges)
                {
                    try
                    {
                        var pts = e?.Tessellate();
                        if (pts == null || pts.Count == 0) continue;
                        foreach (var p in pts)
                        {
                            if (p == null) continue;
                            anyVertex = true;
                            min = new XYZ(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
                            max = new XYZ(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
                        }
                    }
                    catch
                    {
                        // segue o baile
                    }
                }
            }

            // 3) Se ainda assim não coletou nada, devolve bbox nulo seguro
            if (!anyVertex)
                return new BoundingBoxXYZ { Min = XYZ.Zero, Max = XYZ.Zero };

            return new BoundingBoxXYZ { Min = min, Max = max };
        }


        public static Reference GetTopFaceReference(Floor f)
        {
            var opt = new Options { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
            var ge = f.get_Geometry(opt);
            if (ge == null) return null;

            foreach (var obj in ge)
            {
                if (obj is Solid s && s.Faces.Size > 0)
                {
                    foreach (Face face in s.Faces)
                        if (face is PlanarFace pf && pf.FaceNormal.Z > 0.9)
                            return face.Reference;
                }
                else if (obj is GeometryInstance gi)
                {
                    foreach (var g2 in gi.GetInstanceGeometry())
                        if (g2 is Solid s2 && s2.Faces.Size > 0)
                            foreach (Face face in s2.Faces)
                                if (face is PlanarFace pf && pf.FaceNormal.Z > 0.9)
                                    return face.Reference;
                }
            }
            return null;
        }

        /// <summary>Sistema local da parede: X=ao longo, Y=normal horizontal, Z=vertical.</summary>
        public static Transform GetWallLocalTransform(Wall wall)
        {
            var lc = (wall.Location as LocationCurve)?.Curve;
            if (lc == null) return Transform.Identity;

            var p0 = lc.GetEndPoint(0);
            var p1 = lc.GetEndPoint(1);
            var x = (p1 - p0).Normalize();
            var y = wall.Orientation?.Normalize() ?? XYZ.BasisY;
            var z = XYZ.BasisZ;
            var mid = lc.Evaluate(0.5, true);

            var t = Transform.Identity;
            t.Origin = mid;
            t.BasisX = x;
            t.BasisY = y;
            t.BasisZ = z;
            return t;
        }

        /// <summary>Face vertical (preferencial) para parear família face-based em parede.</summary>
        public static Reference GetVerticalFaceReference(Wall wall)
        {
            var opt = new Options { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
            var ge = wall.get_Geometry(opt);
            if (ge == null) return null;

            foreach (var obj in ge)
            {
                if (obj is Solid s && s.Faces.Size > 0)
                {
                    foreach (Face f in s.Faces)
                        if (f is PlanarFace pf && System.Math.Abs(pf.FaceNormal.Z) < 0.01)
                            return f.Reference;
                }
                else if (obj is GeometryInstance gi)
                {
                    foreach (var g2 in gi.GetInstanceGeometry())
                        if (g2 is Solid s2 && s2.Faces.Size > 0)
                            foreach (Face f in s2.Faces)
                                if (f is PlanarFace pf && System.Math.Abs(pf.FaceNormal.Z) < 0.01)
                                    return f.Reference;
                }
            }
            return null;
        }

        public static void SetComments(Element e, string comments)
        {
            var p = e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
            if (p != null && !p.IsReadOnly) p.Set(comments);
        }

        public static string GetComments(Element e)
        {
            var p = e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
            return p != null ? p.AsString() : null;
        }

        // === NOVOS HELPERS ===
        public static Transform GetCurveBasedLocalTransform(Element e)
        {
            // Para elementos com LocationCurve (parede, guarda-corpos, etc.)
            var lc = (e.Location as LocationCurve)?.Curve;
            if (lc == null) return Transform.Identity;

            var p0 = lc.GetEndPoint(0);
            var p1 = lc.GetEndPoint(1);
            var x = (p1 - p0).Normalize();           // ao longo do elemento
            var z = XYZ.BasisZ;                      // vertical global
            var y = z.CrossProduct(x).Normalize();   // normal horizontal coerente
            var mid = lc.Evaluate(0.5, true);

            var t = Transform.Identity;
            t.Origin = mid;
            t.BasisX = x;
            t.BasisY = y;
            t.BasisZ = z;
            return t;
        }

        private const double EPS = 1e-9;

        /// <summary>
        /// Tenta obter uma face planar vertical "oficial" (com Reference válido) do elemento.
        /// Prioriza faces externas em paredes; retorna também a Reference nativa da PlanarFace.
        /// </summary>
        public static bool TryGetVerticalPlanarFaceRef(Element host, out PlanarFace pf, out Reference faceRef)
        {
            pf = null;
            faceRef = null;
            if (host == null) return false;

            // 1) CAMINHO ROBUSTO PARA PAREDES
            if (host is Wall w)
            {
                // Tente face externa, depois interna
                foreach (var shell in new[] { ShellLayerType.Exterior, ShellLayerType.Interior })
                {
                    System.Collections.Generic.IList<Reference> refs = null; // <<-- AQUI: IList<Reference>
                    try { refs = HostObjectUtils.GetSideFaces(w, shell); } catch { }

                    if (refs != null && refs.Count > 0)
                    {
                        foreach (Reference r in refs) // <<-- foreach direto na IList<Reference>
                        {
                            try
                            {
                                var face = host.GetGeometryObjectFromReference(r) as PlanarFace;
                                if (face == null) continue;

                                // Vertical: |Z| ~ 0
                                if (Math.Abs(face.FaceNormal.Z) < 1e-6)
                                {
                                    pf = face;
                                    faceRef = r;
                                    return true;
                                }
                            }
                            catch { /* tenta próxima */ }
                        }
                    }
                }

                // Observação: se a parede for **curva**, as faces laterais serão **cilíndricas** (não planar),
                // então não teremos PlanarFace. Neste MVP, ignoramos essas paredes.
                // (Você pode logar aqui que a parede tem face cilíndrica e foi ignorada.)
            }

            // 2) FALLBACK GERAL (qualquer host) – varre a geometria com ComputeReferences = true
            try
            {
                var opt = new Options
                {
                    ComputeReferences = true,
                    IncludeNonVisibleObjects = false,
                    DetailLevel = ViewDetailLevel.Fine
                };

                var ge = host.get_Geometry(opt);
                if (ge == null) return false;

                foreach (var g in ge)
                {
                    GeometryElement ge2 = null;

                    if (g is GeometryInstance gi) ge2 = gi.GetInstanceGeometry();
                    else if (g is GeometryElement geElem) ge2 = geElem;

                    if (ge2 == null) continue;

                    foreach (var obj in ge2)
                    {
                        if (obj is Solid s && s.Faces.Size > 0)
                        {
                            foreach (Face f in s.Faces)
                            {
                                if (f is PlanarFace p && p.Reference != null)
                                {
                                    if (Math.Abs(p.FaceNormal.Z) < 1e-6)
                                    {
                                        pf = p;
                                        faceRef = p.Reference;
                                        return true;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            return false;
        }

        private static bool TryFromGeomElement(GeometryElement ge, Element host, out PlanarFace pf, out Reference faceRef)
        {
            pf = null; faceRef = null;
            foreach (var obj in ge)
            {
                if (obj is Solid s && s.Faces.Size > 0)
                {
                    // Preferência: paredes → face externa (normal aponta "pra fora")
                    foreach (Face f in s.Faces)
                    {
                        if (f is PlanarFace p && p.Reference != null)
                        {
                            // Vertical = |Z| ~ 0
                            if (Math.Abs(p.FaceNormal.Z) < 1e-6)
                            {
                                // Se for parede, tendemos a preferir a face com normal mais "externa"
                                if (host is Wall w)
                                {
                                    // heurística simples: pega a primeira (ou poderia ordenar por bounding box externa)
                                    pf = p; faceRef = p.Reference; return true;
                                }
                                // Outros hosts: pega a primeira planar vertical
                                pf = p; faceRef = p.Reference; return true;
                            }
                        }
                    }
                }
            }
            return false;
        }
        public static XYZ ProjectToFace(PlanarFace pf, XYZ point)
        {
            if (pf == null || point == null) return point;
            var proj = pf.Project(point);
            return proj != null ? proj.XYZPoint : point;
        }



        /// <summary>
        /// Obtém uma face **vertical** de QUALQUER elemento (útil p/ parede e guarda-corpos) para hospedar família face-based.
        /// </summary>
        public static Reference GetVerticalFaceReference(Element host)
        {
            var opt = new Options { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
            var ge = host.get_Geometry(opt);
            if (ge == null) return null;

            foreach (var obj in ge)
            {
                if (obj is Solid s && s.Faces.Size > 0)
                {
                    foreach (Face f in s.Faces)
                        if (f is PlanarFace pf && System.Math.Abs(pf.FaceNormal.Z) < 0.01)
                            return f.Reference;
                }
                else if (obj is GeometryInstance gi)
                {
                    foreach (var g2 in gi.GetInstanceGeometry())
                        if (g2 is Solid s2 && s2.Faces.Size > 0)
                            foreach (Face f in s2.Faces)
                                if (f is PlanarFace pf && System.Math.Abs(pf.FaceNormal.Z) < 0.01)
                                    return f.Reference;
                }
            }
            return null;
        }

    }
}
