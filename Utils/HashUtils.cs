using System;
using System.Security.Cryptography;
using System.Text;
using Autodesk.Revit.DB;

namespace AutoCutFloorsMVP.Utils
{
    public static class HashUtils
    {
        public static string HashBBox(BoundingBoxXYZ bb, double tolMm)
        {
            if (bb == null) return "N/A";
            double q = Math.Max(tolMm, 1.0);

            string payload =
                $"{Q(UnitConv.ToMm(bb.Min.X), q)}," +
                $"{Q(UnitConv.ToMm(bb.Min.Y), q)}," +
                $"{Q(UnitConv.ToMm(bb.Min.Z), q)}|" +
                $"{Q(UnitConv.ToMm(bb.Max.X), q)}," +
                $"{Q(UnitConv.ToMm(bb.Max.Y), q)}," +
                $"{Q(UnitConv.ToMm(bb.Max.Z), q)}";

            using (var sha = SHA256.Create())
            {
                var bytes = Encoding.UTF8.GetBytes(payload);
                var hash = sha.ComputeHash(bytes);
                return Convert.ToBase64String(hash).Substring(0, 12);
            }
        }

        private static long Q(double v, double quantumMm) => (long)Math.Round(v / quantumMm);
    }
}
