using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace DontSayHello.EditorTools
{
    /// Downloads every street name in Vienna from the Stadt Wien open data street graph (data.wien.gv.at, CC BY 4.0)
    /// and writes the lists the town generator picks from: Resources/City/StreetNames_{Gasse,Strasse,Weg,Quay}.txt.
    /// Re-run: menu Tools > Don't Say Hello > Update Vienna Street Names, or -executeMethod DontSayHello.EditorTools.ViennaStreetNames.Run
    public static class ViennaStreetNames
    {
        const string Url = "https://data.wien.gv.at/daten/geo?service=WFS&request=GetFeature&version=1.1.0&typeName=ogdwien:STRASSENGRAPHOGD&srsName=EPSG:4326&outputFormat=csv&propertyName=FEATURENAME";
        const string OutDir = "Assets/_Game/Resources/City";
        // only letters the game's fonts draw (the phone spells out umlauts itself)
        static readonly Regex Drawable = new Regex(@"^[A-Za-zäöüÄÖÜß .'\-]+$");
        // ramps, underpasses, bridges, footbridges and passages named after the street they belong to ("Unterführung Knotzenbachgasse")
        static readonly Regex Structure = new Regex(@"^((Unbenannte?|Fußweg|Abgang|Aufgang|Stiege)\s|\S*(abfahrt|auffahrt|zufahrt|unterführung|unterfahrung|überführung|brücke|steg|durchgang|rampe|tunnel)\s)", RegexOptions.IgnoreCase);

        [MenuItem("Tools/Don't Say Hello/Update Vienna Street Names")]
        public static void Run()
        {
            string csv;
            using (var http = new System.Net.Http.HttpClient { Timeout = System.TimeSpan.FromMinutes(3) })
                csv = http.GetStringAsync(Url).GetAwaiter().GetResult();
            var all = new HashSet<string>();
            foreach (var line in csv.Split('\n').Skip(1))
            {
                int c = line.LastIndexOf(','); if (c < 0) continue;   // FID,OBJECTID,FEATURENAME (names never contain commas)
                var n = line.Substring(c + 1).Trim().Trim('"'); if (n.Length > 0) all.Add(n);
            }
            var lists = new Dictionary<string, List<string>> { ["Gasse"] = new(), ["Strasse"] = new(), ["Weg"] = new(), ["Quay"] = new() };
            foreach (var n in all)
            {
                if (!Drawable.IsMatch(n) || Structure.IsMatch(n)) continue;
                var l = n.ToLowerInvariant();
                if (l.EndsWith("lände") || l.EndsWith("kai")) lists["Quay"].Add(n);
                else if (l.EndsWith("gasse")) lists["Gasse"].Add(n);
                else if (l.EndsWith("straße") || l.EndsWith("strasse")) lists["Strasse"].Add(n);
                else if (l.EndsWith("weg")) lists["Weg"].Add(n);
            }
            Directory.CreateDirectory(OutDir);
            var report = new List<string>();
            foreach (var kv in lists)
            {
                kv.Value.Sort(System.StringComparer.Ordinal);
                File.WriteAllText($"{OutDir}/StreetNames_{kv.Key}.txt", string.Join("\n", kv.Value) + "\n", new System.Text.UTF8Encoding(false));
                report.Add($"{kv.Key} {kv.Value.Count}");
            }
            AssetDatabase.Refresh();
            Debug.Log($"VIENNA STREET NAMES: {all.Count} unique names in the street graph -> " + string.Join(", ", report));
        }
    }
}
