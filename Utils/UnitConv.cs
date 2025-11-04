using Autodesk.Revit.DB;

namespace AutoCutFloorsMVP.Utils
{
    /// <summary>
    /// Conversões simples mm &lt;→ ft (unidades internas do Revit).
    /// </summary>
    public static class UnitConv
    {
        private const double FtToMm = 304.8;

        public static double ToFeet(double mm) => mm / FtToMm;

        public static double ToMm(double feet) => feet * FtToMm;
    }
}
