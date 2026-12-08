using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using KardashevAscent.Simulation.Solar;

namespace KardashevAscent.Simulation.Stellar
{
    /// <summary>The stellar stage's controls as pure numbers: clock speeds, slider ranges, and the save file text (stellar.json).</summary>
    public static class StellarControls
    {
        /// <summary>Game years per real second: pause, 1, 5, 20.</summary>
        public static readonly double[] YearsPerSecond = { 0.0, 1.0, 5.0, 20.0 };

        /// <summary>The longest real frame the clock steps for (a stalled frame does not jump decades).</summary>
        public const double MaxFrameSeconds = 0.25;

        public const double MinOrbitAu = 0.3, MaxOrbitAu = 1.5;

        public static int ClampSpeed(int index) => Math.Max(0, Math.Min(YearsPerSecond.Length - 1, index));

        /// <summary>Years to step this frame at a speed, for a real frame of this many seconds.</summary>
        public static double YearsThisFrame(int speedIndex, double realSeconds) =>
            YearsPerSecond[ClampSpeed(speedIndex)] * Math.Max(0.0, Math.Min(MaxFrameSeconds, realSeconds));

        /// <summary>Years to step this frame: none while paused (a menu is open), else the chosen speed. The speed choice is kept, so Resume restores it.</summary>
        public static double YearsThisFrame(int speedIndex, double realSeconds, bool paused) =>
            paused ? 0.0 : YearsThisFrame(speedIndex, realSeconds);

        /// <summary>Lowest star brightness: even fully wrapped, the swarm re-emits the light as a dim deep-red infrared glow.</summary>
        public const double StarGlowFloor = 0.15;

        /// <summary>Star brightness as seen from outside: 1 − f, never below <see cref="StarGlowFloor"/>.</summary>
        public static double StarBrightness(double capturedShare) =>
            Math.Max(StarGlowFloor, 1.0 - Math.Max(0.0, Math.Min(1.0, capturedShare)));

        /// <summary>True once the source body has nothing left to mine.</summary>
        public static bool SourceMinedOut(StellarStage s) => s.SourceLeftKg <= 0.0;

        /// <summary>The swarm orbit slider (AU) to metres, kept in its range.</summary>
        public static double OrbitMFromAu(double au) => Math.Max(MinOrbitAu, Math.Min(MaxOrbitAu, au)) * SolarConstants.AstronomicalUnit;
        public static double AuFromOrbitM(double m) => m / SolarConstants.AstronomicalUnit;

        /// <summary>The growth slider (0–100 %) to a share 0–1.</summary>
        public static double ShareFromPercent(double percent) => Math.Max(0.0, Math.Min(100.0, percent)) / 100.0;

        /// <summary>Dyson progress 0–1: the captured share over the Dyson share.</summary>
        public static double DysonProgress(StellarStage s) => Math.Min(1.0, s.CapturedShare / StellarStage.DysonShare);

        static readonly string[] Fields = { "Factories", "CollectorMassKg", "SwarmOrbitM", "GrowthShare", "SourceMinedKg", "Years", "EnergyUsedJ", "EnergyAvailableJ" };

        static double[] Values(StellarState s) => new[] { s.Factories, s.CollectorMassKg, s.SwarmOrbitM, s.GrowthShare, s.SourceMinedKg, s.Years, s.EnergyUsedJ, s.EnergyAvailableJ };

        /// <summary>Version 2: the star system.</summary>
        static readonly string[] SystemFields = { "LuminosityW", "HomeOrbitM", "HomeTypeITargetW", "SourceMassKg", "SourceEscapeVelocityMs", "SourceOrbitM" };

        static double[] SystemValues(StellarState s) => new[] { s.LuminosityW, s.HomeOrbitM, s.HomeTypeITargetW, s.SourceMassKg, s.SourceEscapeVelocityMs, s.SourceOrbitM };

        /// <summary>The state as a flat JSON object (round-trip number format).</summary>
        public static string ToJson(StellarState s)
        {
            var b = new StringBuilder("{\n  \"Version\": ").Append(s.Version.ToString(CultureInfo.InvariantCulture));
            double[] v = Values(s);
            for (int i = 0; i < Fields.Length; i++) b.Append(",\n  \"").Append(Fields[i]).Append("\": ").Append(v[i].ToString("R", CultureInfo.InvariantCulture));
            if (s.Version >= 2)
            {
                double[] w = SystemValues(s);
                for (int i = 0; i < SystemFields.Length; i++) b.Append(",\n  \"").Append(SystemFields[i]).Append("\": ").Append(w[i].ToString("R", CultureInfo.InvariantCulture));
            }
            return b.Append("\n}\n").ToString();
        }

        /// <summary>The state back from <see cref="ToJson"/>, or null when the text is not one (or is from a newer version).</summary>
        public static StellarState FromJson(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var map = new Dictionary<string, double>();
            foreach (string part in text.Trim().TrimStart('{').TrimEnd('}').Split(','))
            {
                int colon = part.IndexOf(':');
                if (colon < 0) continue;
                string key = part.Substring(0, colon).Trim().Trim('"');
                if (!double.TryParse(part.Substring(colon + 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double val)) return null;
                map[key] = val;
            }
            if (!map.TryGetValue("Version", out double version) || version > StellarState.CurrentVersion) return null;
            foreach (string f in Fields) if (!map.ContainsKey(f)) return null;
            if (version >= 2) foreach (string f in SystemFields) if (!map.ContainsKey(f)) return null;
            double Get(string k) => map.TryGetValue(k, out double x) ? x : 0.0;
            return new StellarState
            {
                LuminosityW = Get("LuminosityW"), HomeOrbitM = Get("HomeOrbitM"), HomeTypeITargetW = Get("HomeTypeITargetW"),
                SourceMassKg = Get("SourceMassKg"), SourceEscapeVelocityMs = Get("SourceEscapeVelocityMs"), SourceOrbitM = Get("SourceOrbitM"),
                Version = (int)version, Factories = map["Factories"], CollectorMassKg = map["CollectorMassKg"], SwarmOrbitM = map["SwarmOrbitM"], GrowthShare = map["GrowthShare"],
                SourceMinedKg = map["SourceMinedKg"], Years = map["Years"], EnergyUsedJ = map["EnergyUsedJ"], EnergyAvailableJ = map["EnergyAvailableJ"],
            };
        }
    }
}
