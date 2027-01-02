using System;using System.Linq;using System.Collections.Generic;using System.Diagnostics;using System.IO;
using KardashevAscent.Presentation.Planet;using KardashevAscent.Presentation.UI;using KardashevAscent.Simulation.Game;using KardashevAscent.Simulation.Planet;using KardashevAscent.Simulation.Resources;using KardashevAscent.Simulation.Robots;using KardashevAscent.Simulation.Energy;
// Headless copy of the Unity advice-only replay (ka-tools/r21-commands.txt): press only the NEXT STEP button, then Place, twice per ~25 h step.
class Program { static void Main(string[] a){
 int stopAt=int.TryParse(Environment.GetEnvironmentVariable("KA_STOP"),out int sa)?sa:2; double m2=-1; double stepH=a.Length>0?double.Parse(a[0]):25.0, maxH=a.Length>1?double.Parse(a[1]):14000; string cards=a.Length>2?a[2]:null; int tile=int.TryParse(Environment.GetEnvironmentVariable("KA_TILE"),out int kt)?kt:4325;
 var r=new PlanetRecord{id="mars",displayName="Mars"};
 r.solar.luminosityW=3.828e26;r.solar.semiMajorAxisM=227956038589.6944;r.solar.eccentricity=0.0935;r.solar.yearLengthHours=16487.52;r.solar.dayLengthHours=24.6597;r.solar.obliquityDeg=25.19;r.solar.perihelionLongitudeDeg=250.87;r.solar.opticalDepth=0.5;r.solar.surfacePressureEarth=0.00628;r.solar.diffuseK=0.3;r.solar.airTemperatureC=-59.0;
 r.star.teffK=5772;r.star.count=1;r.planet.radiusM=3393149.2;r.planet.massKg=6.390254e23;r.planet.surfaceGravityMs2=3.7044004790761145;r.planet.bondAlbedo=0.25;r.flags.clouds="none";r.flags.surface="rocky";r.look.terrainSeed=int.TryParse(Environment.GetEnvironmentVariable("KA_SEED"),out int ks)?ks:1964534311;r.look.water="none";r.look.oceanFraction=0.33;r.chemistry.ironMassFraction=0.32;r.chemistry.ancientWater=true;
 var sphere=HexSphere.Create(24);var sim=new PlanetSimulation(sphere,PlanetSurface.Generate(sphere,r.ToSurfaceSettings()),r,tile){WiredGrid=true,LogisticsEnabled=true};sim.InstallStarterRulebook();
 if(Terrains.LandingProblem(sim.GetTile(tile).Terrain) is string noLanding){Console.WriteLine($"tile {tile}: {noLanding}");return;}
 var site=new SiteView{Sim=sim};var placer=new PanelPlacer{simulation=sim,siteView=site};site.Placer=placer;var picker=new TilePicker{View=site};
 UnityEngine.Object.Found[typeof(TilePicker)]=picker;UnityEngine.Object.Found[typeof(PanelPlacer)]=placer;UnityEngine.Object.Found[typeof(SiteView)]=site;
 picker.Select(tile);
 foreach(var m in new[]{BuildMode.ChargingStation,BuildMode.SolarPanel,BuildMode.Battery,BuildMode.Workshop,BuildMode.ResearchStation}) placer.AutoPlace(m);
 placer.AutoPanels(Math.Max(sim.DemandW,PowerGrid.Lander().DemandW)); sim.WireAllBuildings();
 void BuildAt(BuildMode mode,BuildingType type){int home=sim.BaseTileId;if(NextStepAdvisor.FreeSpot(sim,type,out int spot,out _))home=spot;picker.Select(home);placer.Mode=mode;
  for(int s=0;s<sim.SlotCount(home);s++)if(sim.GetBuilding(home,s)==BuildingType.None&&sim.CanPlace(type,home,s)&&sim.RefineryBlocker(type,home,s)==null){site.SetSelected(s);return;}}
 var log=cards!=null?new StreamWriter(cards){AutoFlush=true}:null; string pressed=null; int adviceSlot=-1;
 NextStepAdvisor.Advice Card()=>NextStepAdvisor.Evaluate(sim,picker.SelectedTile,picker.Select,()=>BuildAt(BuildMode.Battery,BuildingType.Battery),()=>placer.Mode=BuildMode.SolarPanel,()=>{},()=>BuildAt(BuildMode.SolarPanel,BuildingType.SolarPanel),()=>placer.Mode=BuildMode.Workshop,t=>BuildAt(t==BuildingType.AluminaPlant?BuildMode.AluminaPlant:BuildMode.Electrolyser,t));
 var wall=Stopwatch.StartNew();double next=0;int brown=0,wait=0,n=0;double m1=-1;
 while(sim.TimeHours<maxH){ double end=sim.TimeHours+stepH;while(sim.TimeHours<end-1e-9)sim.Tick(Math.Min(0.25,end-sim.TimeHours));
  n++;if(sim.IsBrownout)brown++; if(m1<0&&sim.MilestonesReached>=1)m1=sim.TimeHours;
  if(m2<0&&sim.MilestonesReached>=2)m2=sim.TimeHours; bool stop=sim.MilestonesReached>=stopAt;
  if(sim.TimeHours>=next||stop){next+=500;var M=sim.Materials;int bb=0,bs=0,ps=0;foreach(var b in sim.CaptureState().Buildings){if(b.Type==BuildingType.Battery){if(b.UnderConstruction)bs++;else bb++;}if(b.Type==BuildingType.SolarPanel&&!b.UnderConstruction)ps++;}
   Console.WriteLine($"t={sim.TimeHours:0} ms={sim.MilestonesReached} cells={sim.RefineryCount(RefineryKind.Electrolyser)} shops={sim.WorkshopCount} bat={bb}+{bs} panels={ps} robots={sim.Workforce.Robots.Count} Cu={M[Material.Copper]:0} Al={M[Material.Aluminium]:0} Na={M[Material.Sodium]:0} avgMW={sim.DayAveragePowerW/1e6:0.00} brown={brown} nobutton={wait}/{2*n} target={sim.DemandTargetW/1e6:0.0} dem={sim.DemandW/1e6:0.0} gen={sim.GenerationW/1e6:0.0} cap={sim.BatteryCapacityWh/1e6:0} curtY={sim.CurtailedWhYesterday/1e6:0} strand={sim.StrandedGenerationW/1e6:0.0} overl={sim.OverloadLossW/1e6:0.0} thin={sim.ThinLinesMeanW/1e6:0.0} unw={sim.UnwiredBuildings().Count()} lines={sim.LineTiles().Count()} wall={wall.Elapsed.TotalSeconds:0}s");}
  if(stop)break;
  foreach(var p in new List<SurveyPuzzle>(sim.SurveyPuzzles))for(int m=0;m<p.Materials.Count;m++){if(p.IsSolved(m))continue;double sum=0;int k=0;foreach(var row in p.Rows)if(row.Grades!=null&&m<row.Grades.Length){sum+=row.Grades[m];k++;}sim.AnswerSurveyMaterial(p.Tile,m,k>0?sum/k:0,out _);}
  if(sim.Notebook!=null&&!sim.Notebook.KnowsLatitude(sim.BaseTileId))sim.Notebook.RecordLatitude(sim.BaseTileId,sim.GetTile(sim.BaseTileId).Latitude*180/Math.PI,"replay");
  for(int i=0;i<2;i++){var c=Card(); if(pressed!=null&&(c==null||c.ButtonLabel!=pressed)){if(adviceSlot>=0&&site.SelectedSlot==adviceSlot)site.SetSelected(-1);adviceSlot=-1;pressed=null;}
   if(c?.ButtonAction==null)wait++; else{int before=site.SelectedSlot;pressed=c.ButtonLabel;Ui.Robots=false;c.ButtonAction();if(site.SelectedSlot>=0&&site.SelectedSlot!=before)adviceSlot=site.SelectedSlot;if(Ui.Robots&&sim.MilestonesReached>=RobotTech.UnlockMilestone(RobotKind.General))sim.OrderRobot(RobotKind.General);}
   bool ok=placer.Place(); log?.WriteLine($"{sim.TimeHours:0}\t{(c?.ButtonAction!=null?c.ButtonLabel:"-")}\t{ok}\t{c?.Text?.Replace('\n',' ')}");}
 }
 Console.WriteLine($"RESULT lat={sim.GetTile(tile).Latitude*180/Math.PI:0} M1={m1:0} M2={(m2>=0?m2.ToString("0"):"none")}{(stopAt>2?$" M{stopAt}="+(sim.MilestonesReached>=stopAt?sim.TimeHours.ToString("0"):"none"):"")} brown={brown} nobutton={wait}/{2*n} wall={wall.Elapsed.TotalSeconds:0}s");
}}
