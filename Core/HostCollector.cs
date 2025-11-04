using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoCutFloorsMVP.Utils; // UnitConv

namespace AutoCutFloorsMVP.Core
{
    /// <summary>
    /// Coleta hosts conforme tipo e, opcionalmente, por nível.
    /// - Se levelOrNull == null => nenhum filtro de nível (Todos os níveis).
    /// - Se levelOrNull != null => filtro por FAIXA VERTICAL (±2 m) usando BoundingBox.
    /// </summary>
    public static class HostCollector
    {
        public enum HostKind { Floor, Wall, Railing }

        public class HostItem
        {
            public Element Element { get; set; }
            public HostKind Kind { get; set; }
            public Level Level { get; set; }  // nível “representativo” do host
        }

        // Faixa vertical para “pertencer ao nível” (ajuste se desejar)
        private const double LEVEL_BAND_MM = 2000.0;

        public static IList<HostItem> Collect(Document doc, Level levelOrNull, HostKind kind)
        {
            var res = new List<HostItem>();
            var allLevels = GetAllLevels(doc);

            // Coleta base por classe/categoria
            IEnumerable<Element> baseQuery = Enumerable.Empty<Element>();
            if (kind == HostKind.Floor)
            {
                baseQuery = new FilteredElementCollector(doc)
                    .OfClass(typeof(Floor))
                    .WhereElementIsNotElementType()
                    .Cast<Element>();
            }
            else if (kind == HostKind.Wall)
            {
                baseQuery = new FilteredElementCollector(doc)
                    .OfClass(typeof(Wall))
                    .WhereElementIsNotElementType()
                    .Cast<Element>();
            }
            else // Railing
            {
                baseQuery = new FilteredElementCollector(doc)
                    .OfClass(typeof(Railing))
                    .WhereElementIsNotElementType()
                    .Cast<Element>();
            }

            // Remove elementos de vista, nulos, sem BBox (por segurança)
            var elems = baseQuery
                .Where(e => e != null && !e.ViewSpecific && e.get_BoundingBox(null) != null)
                .ToList();

            // 1) "Todos os níveis" => sem filtro vertical
            if (levelOrNull == null)
            {
                foreach (var e in elems)
                {
                    res.Add(new HostItem
                    {
                        Element = e,
                        Kind = kind,
                        Level = ResolveDisplayLevel(doc, allLevels, e, null) // tenta LevelId, senão o mais próximo
                    });
                }
                return res;
            }

            // 2) Com nível selecionado => filtro por faixa vertical em torno da elevação do nível
            double z = levelOrNull.Elevation;
            double bandFt = UnitConv.ToFeet(LEVEL_BAND_MM);

            foreach (var e in elems)
            {
                var bb = e.get_BoundingBox(null);
                if (bb == null) continue;

                // Interseção com faixa [z - band, z + band]
                bool crossesBand = bb.Max.Z >= (z - bandFt) && bb.Min.Z <= (z + bandFt);
                if (!crossesBand) continue;

                res.Add(new HostItem
                {
                    Element = e,
                    Kind = kind,
                    Level = levelOrNull // quando o usuário escolhe um nível, mostramos esse
                });
            }

            return res;
        }

        // ---------- helpers ----------

        private static IList<Level> GetAllLevels(Document doc)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .ToList();
        }

        /// <summary>
        /// Tenta obter um Level "representativo" para exibir no relatório quando
        /// não há nível selecionado no UI.
        /// </summary>
        private static Level ResolveDisplayLevel(Document doc, IList<Level> allLevels, Element e, Level preferred)
        {
            if (preferred != null) return preferred;

            // 1) Tente LevelId direto
            var lvl = doc.GetElement(e.LevelId) as Level;
            if (lvl != null) return lvl;

            // 2) Pega z-médio do elemento e acha o nível mais próximo
            var bb = e.get_BoundingBox(null);
            if (bb != null)
            {
                double zMid = (bb.Min.Z + bb.Max.Z) * 0.5;
                Level nearest = null;
                double best = double.MaxValue;
                foreach (var l in allLevels)
                {
                    double d = Math.Abs(l.Elevation - zMid);
                    if (d < best)
                    {
                        best = d;
                        nearest = l;
                    }
                }
                if (nearest != null) return nearest;
            }

            return null;
        }
    }
}
