using Autodesk.Revit.UI;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace AutoCutFloorsMVP.Core
{
    /// <summary>
    /// Gera CSV no Desktop com os resultados.
    /// </summary>
    public class Reporting
    {
        public List<Row> Items { get; } = new List<Row>();

        public class Row
        {
            public int Index { get; set; }
            public int HostId { get; set; }
            public string HostLevel { get; set; }
            public string LinkName { get; set; }
            public string LinkRef { get; set; }
            public string Method { get; set; }
            public string SizeMM { get; set; }
            public double ClearanceMM { get; set; }
            public string OpenMethod { get; set; }
            public string Status { get; set; }
            public string Message { get; set; }
        }

        public void Add(IntersectService.Candidate c)
        {
            Items.Add(new Row
            {
                Index = c.Index,
                HostId = c.HostId,
                HostLevel = c.HostLevel,
                LinkName = c.LinkName,
                LinkRef = c.LinkRef,
                Method = c.Method,
                SizeMM = $"{c.WidthMm:0.#}x{c.HeightMm:0.#}",
                ClearanceMM = c.ClearanceMM,
                OpenMethod = string.IsNullOrEmpty(c.OpenMethod) ? "-" : c.OpenMethod,
                Status = c.Status,
                Message = c.Message
            });
        }

        public string SaveCsvToDesktop()
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var ts = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            var path = Path.Combine(desktop, $"AutoCutsMVP_{ts}.csv");

            using (var sw = new StreamWriter(path))
            {
                sw.WriteLine("Timestamp,HostId,HostLevel,LinkName,LinkElemId/GeomHash,Method,Width(mm),Height(mm),Clearance(mm),OpeningMethod,Status,Message");

                string now = DateTime.Now.ToString("s", CultureInfo.InvariantCulture);

                foreach (var r in Items)
                {
                    // Width/Height já em "WxH"
                    var parts = r.SizeMM.Split('x');
                    var w = parts.Length > 0 ? parts[0] : "";
                    var h = parts.Length > 1 ? parts[1] : "";

                    sw.WriteLine($"{now},{r.HostId},{Csv(r.HostLevel)},{Csv(r.LinkName)},{Csv(r.LinkRef)},{r.Method},{w},{h},{r.ClearanceMM},{r.OpenMethod},{r.Status},{Csv(r.Message)}");
                }
            }
            
            return path;
        }

        private string Csv(string v)
        {
            if (v == null) return "";
            if (v.Contains(",") || v.Contains("\""))
                return "\"" + v.Replace("\"", "\"\"") + "\"";
            return v;
        }
    }
}
