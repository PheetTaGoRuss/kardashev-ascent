using System.IO;
using KardashevAscent.Simulation.Stellar;
using UnityEngine;

namespace KardashevAscent.Presentation.Stellar
{
    /// <summary>Owns the stellar stage (the Sun, Mercury, Earth) and steps it in real time while the stage is shown and not paused.</summary>
    public sealed class StellarRunner : MonoBehaviour
    {
        public StellarStage Stage { get; private set; } = new StellarStage(StarSystem.Sun());

        /// <summary>Index into <see cref="StellarControls.YearsPerSecond"/>: 0 paused, 1, 5, 20 years a second.</summary>
        public int SpeedIndex = 1;

        /// <summary>False while a menu is open over the stage.</summary>
        public bool Running;

        /// <summary>True while the stellar pause menu is open: the clock stops, the speed choice is kept.</summary>
        public bool MenuOpen;

        public static string FilePath => Path.Combine(Application.persistentDataPath, "stellar.json");

        /// <summary>The last save or load result, for the pause menu.</summary>
        public string Message { get; private set; } = "";

        public void NewStage() => Stage = new StellarStage(StarSystem.Sun());
        public void NewStage(StarSystem system) => Stage = new StellarStage(system);

        void Update()
        {
            double years = StellarControls.YearsThisFrame(SpeedIndex, Time.unscaledDeltaTime, !Running || MenuOpen);
            if (years > 0.0) Stage.Step(years);
        }

        public void Save()
        {
            try { File.WriteAllText(FilePath, StellarControls.ToJson(Stage.Capture())); Message = "Saved."; }
            catch (System.Exception e) { Message = "Could not save: " + e.Message; }
        }

        public bool HasSave => File.Exists(FilePath);

        public void Load()
        {
            try
            {
                StellarState s = HasSave ? StellarControls.FromJson(File.ReadAllText(FilePath)) : null;
                if (s == null) { Message = "No stellar save to load."; return; }
                StellarStage stage = StellarStage.FromState(s);   // around the star it was saved with (a version 1 save: the Sun)
                if (stage == null) { Message = "That save is from a newer version."; return; }
                Stage = stage;
                Message = $"Loaded: year {stage.Years:0.0}.";
            }
            catch (System.Exception e) { Message = "Could not load: " + e.Message; }
        }
    }
}
