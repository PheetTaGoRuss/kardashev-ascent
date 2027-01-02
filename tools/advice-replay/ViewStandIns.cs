// Stand-ins for the Unity views the advisor touches (TilePicker, PanelPlacer, SiteView) and the windows it opens. BuildMode and TypeOf are copied from
// PanelPlacer.cs: update them here when a build mode is added there.
using System;using System.Collections.Generic;using KardashevAscent.Simulation.Game;using KardashevAscent.Simulation.Planet;using KardashevAscent.Simulation.Resources;
namespace UnityEngine { public class Object { public static readonly Dictionary<Type,object> Found=new Dictionary<Type,object>(); public static T FindFirstObjectByType<T>() where T:class => Found.TryGetValue(typeof(T),out var o)?(T)o:null; } }
namespace KardashevAscent.Presentation.Planet {
 public enum BuildMode
    {
        SolarPanel,
        Battery,
        /// <summary>Robot Workshop (phase 3b).</summary>
        Workshop,
        /// <summary>Robot charging station (spec v2 §7).</summary>
        ChargingStation,
        /// <summary>Network relay (workforce v2 stage E).</summary>
        Relay,
        /// <summary>Solar panels on pontoons over shallow sea or wetland.</summary>
        FloatingSolar,
        /// <summary>Research Station: measurements and experiments (director 2026-11-14).</summary>
        ResearchStation,
        /// <summary>Refinery module: alumina (director 2026-11-15). Next to a Workshop.</summary>
        AluminaPlant,
        /// <summary>Refinery module: electrolysis. Next to a Workshop.</summary>
        Electrolyser,
        /// <summary>Free-flow tidal turbine on shallow sea (director 2026-11-19).</summary>
        TidalTurbine,
        /// <summary>Wave-energy converter line on shallow sea (director 2026-11-19).</summary>
        WaveConverter,
        /// <summary>Wind turbine on land (T2, 2026-11-25): needs the wind mast experiment.</summary>
        WindTurbine,
        /// <summary>Tidal barrage across a bay (director 2026-11-19).</summary>
        TidalBarrage,
        /// <summary>Power line: wires a tile into the colony grid (director 2026-11-20).</summary>
        PowerLine,
        /// <summary>High-voltage line: far higher capacity (opens at milestone 1).</summary>
        HighVoltageLine,
        /// <summary>Storage yard for bulk solids (mission operations MO-05).</summary>
        StorageYard,
        SealedStore,
        GasTank,
        /// <summary>Transformer: joins the 33 kV and 500 kV AC classes (AC milestone).</summary>
        Transformer,
        /// <summary>Inverter: DC generation onto an AC line.</summary>
        Inverter,
        /// <summary>Rectifier: an AC line into the DC grid.</summary>
        Rectifier,
        /// <summary>Refinery module: remelts scrap into metal (RS-09, milestone 2). Next to a Workshop.</summary>
        Recycler,
        /// <summary>Fission reactor (EN-11): needs the reactor licence experiment.</summary>
        FissionReactor,
        /// <summary>District (rule A, milestone 3): a load centre using the power made within 4 grid hops. Upgrades to a Metropolis at milestone 6.</summary>
        District,
        /// <summary>Mass Driver (M8): launches material on spare power; it starts the stellar stage.</summary>
        MassDriver,
        /// <summary>Rectenna (M9): receives the beam from orbital collectors made of launched aluminium.</summary>
        Rectenna,
        /// <summary>Hydrogen store (W1, milestone 3): electrolyser, tank and fuel cell; long backup after the batteries.</summary>
        HydrogenStore,
    }
 public class TilePicker { public int SelectedTile=-1; public SiteView View; public void Select(int t){ if(t!=SelectedTile){SelectedTile=t; View.Open(t);} } }
 public class SiteView { public TileSite Site; public int SelectedSlot=-1; public PlanetSimulation Sim; public PanelPlacer Placer; public void SetSelected(int s){SelectedSlot=s;Many.Clear();} public readonly List<int> Many=new List<int>(); public void SetSelection(List<int> l){if(l.Count==1){SetSelected(l[0]);return;} SelectedSlot=-1;Many.Clear();Many.AddRange(l);}
   public void Open(int t){ SelectedSlot=-1; Site=t<0?null:TileSite.Create(Sim.Sphere,t,Sim.SiteRings); Placer.OnTile(t);} }
 public class PanelPlacer { public BuildMode Mode=BuildMode.SolarPanel; public PlanetSimulation simulation; public SiteView siteView; public int tile=-1; double tilt,az;
 public static BuildingType TypeOf(BuildMode m) =>
            m == BuildMode.FloatingSolar ? BuildingType.FloatingSolar :
            m == BuildMode.Battery ? BuildingType.Battery : m == BuildMode.Workshop ? BuildingType.Workshop
            : m == BuildMode.ChargingStation ? BuildingType.ChargingStation
            : m == BuildMode.Relay ? BuildingType.Relay
            : m == BuildMode.ResearchStation ? BuildingType.ResearchStation
            : m == BuildMode.AluminaPlant ? BuildingType.AluminaPlant
            : m == BuildMode.Electrolyser ? BuildingType.Electrolyser
            : m == BuildMode.Recycler ? BuildingType.Recycler
            : m == BuildMode.TidalTurbine ? BuildingType.TidalTurbine
            : m == BuildMode.WaveConverter ? BuildingType.WaveConverter
            : m == BuildMode.WindTurbine ? BuildingType.WindTurbine
            : m == BuildMode.FissionReactor ? BuildingType.FissionReactor
            : m == BuildMode.District ? BuildingType.District
            : m == BuildMode.MassDriver ? BuildingType.MassDriver
            : m == BuildMode.Rectenna ? BuildingType.Rectenna
            : m == BuildMode.HydrogenStore ? BuildingType.HydrogenStore
            : m == BuildMode.TidalBarrage ? BuildingType.TidalBarrage
            : m == BuildMode.PowerLine ? BuildingType.PowerLine
            : m == BuildMode.HighVoltageLine ? BuildingType.HighVoltageLine
            : m == BuildMode.StorageYard ? BuildingType.StorageYard
            : m == BuildMode.SealedStore ? BuildingType.SealedStore
            : m == BuildMode.GasTank ? BuildingType.GasTank
            : m == BuildMode.Transformer ? BuildingType.Transformer
            : m == BuildMode.Inverter ? BuildingType.Inverter
            : m == BuildMode.Rectifier ? BuildingType.Rectifier : BuildingType.SolarPanel;public static bool IsStorageMode(BuildMode m) => m == BuildMode.StorageYard || m == BuildMode.SealedStore || m == BuildMode.GasTank || IsConverterMode(m);public static bool IsConverterMode(BuildMode m) => m == BuildMode.Transformer || m == BuildMode.Inverter || m == BuildMode.Rectifier;public static bool IsWireMode(BuildMode m) => m == BuildMode.PowerLine || m == BuildMode.HighVoltageLine;
  public void OnTile(int t){ tile=t; if(t<0)return;
    for(int s=0;s<simulation.SlotCount(t);s++){ var b=simulation.GetBuilding(t,s); if((b==BuildingType.SolarPanel||b==BuildingType.FloatingSolar)&&simulation.TryGetPanelAngles(t,s,out double x,out double a)){tilt=x;az=a;return;} }
    tilt=0; az=KardashevAscent.Simulation.Solar.PanelModel.EquatorFacingAzimuth(simulation.GetTile(t).Latitude); }
  public bool Place(){ if(siteView.Many.Count==0)return PlaceAt(siteView.SelectedSlot); bool any=false; foreach(int s in siteView.Many)any|=PlaceAt(s); siteView.Many.Clear(); return any; }
  bool Occ(int s)=>simulation.GetBuilding(tile,s)!=BuildingType.None;
  public bool AutoPlace(BuildMode w){ var was=Mode; Mode=w; bool done=false; for(int s=0;s<simulation.SlotCount(tile)&&!done;s++) if(!Occ(s)&&simulation.CanPlace(TypeOf(w),tile,s)){ done=PlaceAt(s); if(done)simulation.PlaceBuildingWire(tile,s);} Mode=was; return done; }
  public void AutoPanels(double p){ var one=simulation.PreviewPanel(tile,tilt,az); double m=one.CanPlace?one.EnergyPerYearWh/8766.0:0; if(!(m>0))return; int want=Math.Clamp((int)Math.Ceiling(1.3*p/m),0,60)-simulation.PanelCount(tile); var was=Mode; Mode=BuildMode.SolarPanel; int n=0; for(int s=0;s<simulation.SlotCount(tile)&&n<want;s++) if(!Occ(s)&&simulation.CanPlace(BuildingType.SolarPanel,tile,s)&&PlaceAt(s))n++; Mode=was; }
  bool PlaceAt(int s){ if(tile<0||s<0)return false; if(IsWireMode(Mode))return simulation.PlaceBuildingWire(tile,s); if(Occ(s))return false;
   switch(Mode){ case BuildMode.SolarPanel:return simulation.PlacePanel(tile,s,tilt,az); case BuildMode.FloatingSolar:return simulation.PlaceFloatingPanel(tile,s,tilt,az); case BuildMode.Battery:return simulation.PlaceBattery(tile,s);
    case BuildMode.AluminaPlant:case BuildMode.Electrolyser:case BuildMode.Recycler:return simulation.PlaceRefinery(TypeOf(Mode),tile,s); case BuildMode.Workshop:return simulation.PlaceWorkshop(tile,s); case BuildMode.ResearchStation:return simulation.PlaceResearchStation(tile,s);
    case BuildMode.ChargingStation:return simulation.PlaceChargingStation(tile,s); case BuildMode.Relay:return simulation.PlaceRelay(tile,s); }
   if(IsStorageMode(Mode))return simulation.PlaceStorage(TypeOf(Mode),tile,s); throw new Exception("mode "+Mode); }
 } }
namespace KardashevAscent.Presentation.UI { 
 public static class Ui{ public static bool Robots; }
 static class SystemTabs{public static void Open(string s){}} static class GuideWindow{public static void Open(string s){}} static class ManufacturingWindow{public static void ShowRobots(){Ui.Robots=true;}} static class GridSchematicWindow{public static void OpenUnwiredOnly(){}}
 static class WorkforceView{public static void ShowTasks(){} public static void ShowPriority(KardashevAscent.Simulation.Robots.TaskKind k){}} static class WireTool{public static void Notify(string m,bool p){}} }
namespace KardashevAscent.Presentation.UI { public static class Format { public static string Power(double w)=>$"{w/1e6:0.00} MW"; } public static class PuzzleShelf { public static string SurveyKey(int t)=>""; public static void Focus(string k){} } }
