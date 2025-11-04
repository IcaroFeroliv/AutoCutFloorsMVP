using System;
using System.Linq;
using Autodesk.Revit.DB;
using AutoCutFloorsMVP.Utils;

namespace AutoCutFloorsMVP.Core
{
    public class Idempotency
    {
        private readonly Document _doc;
        private readonly double _tolMm;
        private readonly double _tolFt;

        public Idempotency(Document doc, double tolMm)
        {
            _doc = doc;
            _tolMm = tolMm;
            _tolFt = UnitConv.ToFeet(tolMm);
        }

        public string BuildSignature(IntersectService.Candidate c)
        {
            double wRounded = Math.Round(c.WidthMm / _tolMm) * _tolMm;
            double hRounded = Math.Round(c.HeightMm / _tolMm) * _tolMm;
            string hostType = c.Kind.ToString(); // Floor | Wall
            string s = $"{hostType}|{c.HostId}|{c.LinkName}|{c.LinkRef}|{c.Method}|{wRounded:0.#}x{hRounded:0.#}|clear:{c.ClearanceMM:0.#}";
            c.SignatureHint = s;
            return s;
        }

        public bool ExistsSimilarOpening(string signature, IntersectService.Candidate c, out string reason)
        {
            var openings = new FilteredElementCollector(_doc)
                .OfClass(typeof(Opening))
                .Cast<Opening>()
                .ToList();

            foreach (var op in openings)
            {
                string comments = GeometryUtils.GetComments(op);
                if (!string.IsNullOrEmpty(comments) && comments.Equals(signature, StringComparison.Ordinal))
                {
                    reason = "signature";
                    return true;
                }
            }

            var pMin = c.P1; var pMax = c.P2;
            var center = (pMin + pMax) * 0.5;
            double halfW = Math.Abs(pMax.X - pMin.X) * 0.5;
            double halfH = Math.Abs(pMax.Y - pMin.Y) * 0.5;

            foreach (var op in openings)
            {
                var bb = op.get_BoundingBox(null);
                if (bb == null) continue;
                var oCenter = (bb.Min + bb.Max) * 0.5;

                if (center.DistanceTo(oCenter) <= _tolFt)
                {
                    double ow = Math.Abs(bb.Max.X - bb.Min.X);
                    double oh = Math.Abs(bb.Max.Y - bb.Min.Y);

                    if (Math.Abs(ow - 2 * halfW) <= _tolFt && Math.Abs(oh - 2 * halfH) <= _tolFt)
                    {
                        reason = "bbox~";
                        return true;
                    }
                }
            }

            reason = null;
            return false;
        }
    }
}
