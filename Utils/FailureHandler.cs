using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace AutoCutFloorsMVP.Utils
{
    /// <summary>
    /// Suprime popups e tenta resolver automaticamente erros de "join".
    /// - Apaga todos os avisos (warnings).
    /// - Para erros, tenta ResolveFailure; se ainda restar, prossegue com commit (sem diálogo).
    /// </summary>
    public class AutoDisjoinFailurePreprocessor : IFailuresPreprocessor
    {
        public FailureProcessingResult PreprocessFailures(FailuresAccessor fa)
        {
            IList<FailureMessageAccessor> failures = fa.GetFailureMessages();
            foreach (var f in failures)
            {
                var severity = f.GetSeverity();

                // Apaga todos os avisos silenciosamente
                if (severity == FailureSeverity.Warning)
                {
                    fa.DeleteWarning(f);
                    continue;
                }

                // Para erros, tenta resolver e seguir adiante
                if (severity == FailureSeverity.Error)
                {
                    // Heurística: erros típicos de união impedindo abertura.
                    try { fa.ResolveFailure(f); } catch { }

                    // Mesmo que reste algo, pedimos para prosseguir o commit sem abrir diálogos.
                    return FailureProcessingResult.ProceedWithCommit;
                }
            }

            return FailureProcessingResult.Continue;
        }
    }
}
