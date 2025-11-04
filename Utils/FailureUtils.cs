using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;

namespace AutoCutFloorsMVP.Utils
{
    /// <summary>
    /// Preprocessador simples para silenciar warnings comuns de criação de aberturas.
    /// </summary>
    public class SimpleFailuresPreprocessor : IFailuresPreprocessor
    {
        public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
        {
            foreach (var f in failuresAccessor.GetFailureMessages())
            {
                // Deleta avisos não-críticos
                if (f.GetSeverity() == FailureSeverity.Warning)
                {
                    failuresAccessor.DeleteWarning(f);
                }
            }
            return FailureProcessingResult.Continue;
        }
    }
}
