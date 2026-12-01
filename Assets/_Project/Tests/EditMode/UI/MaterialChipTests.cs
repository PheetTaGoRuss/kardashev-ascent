using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.UI
{
    /// <summary>Source scan (the test assembly cannot see Presentation): every Material has its own chip symbol and colour.</summary>
    public class MaterialChipTests
    {
        static string Read(string rel)
        {
            foreach (string start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
            {
                string d = start;
                while (d != null && !Directory.Exists(Path.Combine(d, "Assets", "_Project"))) d = Path.GetDirectoryName(d);
                if (d != null) return File.ReadAllText(Path.Combine(d, "Assets", "_Project", rel));
            }
            Assert.Ignore("project folder not found");
            return null;
        }

        static string[] Members()
        {
            string src = Read("Scripts/Simulation/Resources/Material.cs");
            string body = Regex.Match(src, @"enum Material\s*\{(.*?)\n    \}", RegexOptions.Singleline).Groups[1].Value;
            body = Regex.Replace(body, @"///.*", "");
            return body.Split(',').Select(x => x.Trim()).Where(x => Regex.IsMatch(x, @"^\w+$")).ToArray();
        }

        static string Method(string name)
        {
            string src = Read("Scripts/Presentation/UI/MaterialChips.cs");
            int i = src.IndexOf(" " + name + "(Material m)", StringComparison.Ordinal);
            Assert.GreaterOrEqual(i, 0);
            int j = src.IndexOf("default:", i, StringComparison.Ordinal);
            return src.Substring(i, j - i);
        }

        [Test]
        public void EveryMaterialHasItsOwnSymbol()
        {
            string body = Method("SymbolOf");
            var seen = new Dictionary<string, string>();
            string[] members = Members();
            Assert.Greater(members.Length, 10);
            foreach (string m in members)
            {
                Match c = Regex.Match(body, @"case Material\." + m + @":\s*return\s*""([^""]+)""");
                Assert.IsTrue(c.Success, m + " has no case in MaterialChips.SymbolOf");
                string sym = c.Groups[1].Value;
                Assert.IsFalse(seen.ContainsKey(sym), m + " shares the symbol " + sym + " with " + (seen.ContainsKey(sym) ? seen[sym] : ""));
                seen[sym] = m;
            }
        }

        [Test]
        public void EveryMaterialHasItsOwnColour()
        {
            string body = Method("ColourOf");
            var seen = new HashSet<string>();
            foreach (string m in Members())
            {
                Match c = Regex.Match(body, @"case Material\." + m + @":\s*return new Color\(([^)]*)\)");
                Assert.IsTrue(c.Success, m + " has no case in MaterialChips.ColourOf");
                Assert.IsTrue(seen.Add(Regex.Replace(c.Groups[1].Value, @"\s", "")), m + " shares its colour");
            }
        }
    }
}
