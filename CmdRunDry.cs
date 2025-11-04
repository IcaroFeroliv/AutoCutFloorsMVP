using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;

namespace AutoCutFloorsMVP

{
    /// <summary>
    /// Abre a UI em modo Dry-Run.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class CmdRunDry : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, Autodesk.Revit.DB.ElementSet elements)
        {
            var ui = new UI.MainWindow(commandData, isApplyMode: false);
            ui.ShowDialog(); // modal
            return Result.Succeeded;
        }
    }
}
