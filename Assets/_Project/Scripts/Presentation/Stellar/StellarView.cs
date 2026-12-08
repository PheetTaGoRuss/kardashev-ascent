using KardashevAscent.Presentation.Star;
using KardashevAscent.Simulation.Solar;
using KardashevAscent.Simulation.Stellar;
using UnityEngine;

namespace KardashevAscent.Presentation.Stellar
{
    /// <summary>
    /// A top-down view of the star system, far from the planet, with its own camera drawn over every other one. Radii are compressed
    /// (10 units × √(a / AU)) so Mercury, the swarm and Earth fit together; the order of the orbits is kept.
    /// </summary>
    public sealed class StellarView : MonoBehaviour
    {
        /// <summary>Where the system sits: far below the planet so the two never meet.</summary>
        static readonly Vector3 Origin = new Vector3(0f, -200000f, 0f);
        const float UnitsPerSqrtAu = 10f;
        const int CircleSegments = 160;

        StellarRunner runner;
        Camera cam;
        Material starMat, sourceMat, homeMat;
        Transform star, source, home;
        LineRenderer sourceOrbit, homeOrbit, swarmRing;
        float angle;

        static float Radius(double orbitM) => UnitsPerSqrtAu * Mathf.Sqrt((float)(orbitM / SolarConstants.AstronomicalUnit));

        public static StellarView Create(StellarRunner runner)
        {
            var go = new GameObject("Stellar View");
            go.transform.position = Origin;
            var v = go.AddComponent<StellarView>();
            v.runner = runner;
            v.Build();
            return v;
        }

        static Material Unlit(Color c)
        {
            var m = new Material(Shader.Find("Sprites/Default")) { color = c };
            return m;
        }

        Transform Ball(string name, float size, Material mat)
        {
            var b = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            b.name = name;
            Destroy(b.GetComponent<Collider>());
            b.transform.SetParent(transform, false);
            b.transform.localScale = Vector3.one * size;
            b.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return b.transform;
        }

        LineRenderer Circle(string name, Color c, float width)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.loop = true;
            lr.positionCount = CircleSegments;
            lr.widthMultiplier = width;
            lr.material = Unlit(Color.white);
            lr.startColor = lr.endColor = c;
            return lr;
        }

        static void SetRadius(LineRenderer lr, float r)
        {
            for (int i = 0; i < CircleSegments; i++)
            {
                float a = i * Mathf.PI * 2f / CircleSegments;
                lr.SetPosition(i, new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
            }
        }

        void Build()
        {
            var camGo = new GameObject("Stellar Camera");
            camGo.transform.SetParent(transform, false);
            camGo.transform.localPosition = new Vector3(0f, 60f, 0f);
            camGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 14f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.01f, 0.012f, 0.03f);
            cam.depth = 100f;   // over the planet's cameras
            cam.nearClipPlane = 1f; cam.farClipPlane = 200f;

            starMat = Unlit(Color.white); sourceMat = Unlit(new Color(0.62f, 0.58f, 0.55f)); homeMat = Unlit(new Color(0.35f, 0.6f, 1f));
            star = Ball("Star", 2.4f, starMat);
            source = Ball("Source body", 0.55f, sourceMat);
            home = Ball("Home planet", 0.8f, homeMat);
            var sys = runner.Stage.System;
            sourceOrbit = Circle("Source orbit", new Color(0.6f, 0.6f, 0.6f, 0.45f), 0.06f);
            SetRadius(sourceOrbit, Radius(sys.SourceOrbitM));
            homeOrbit = Circle("Home orbit", new Color(0.35f, 0.6f, 1f, 0.5f), 0.06f);
            SetRadius(homeOrbit, Radius(sys.HomeOrbitM));
            swarmRing = Circle("Swarm", new Color(1f, 0.78f, 0.36f, 0.1f), 0.7f);
        }

        public void SetShown(bool shown)
        {
            gameObject.SetActive(shown);
        }

        void Update()
        {
            StellarStage s = runner.Stage;
            double f = s.CapturedShare;
            // the star dims and reddens as the swarm takes its light (the infrared excess)
            Color sun = StarColor.FromTemperature(5772.0);
            // never black: a fully wrapped star still shows as a dim deep-red infrared glow
            Color c = Color.Lerp(sun, new Color(0.9f, 0.18f, 0.08f), (float)f) * (float)StellarControls.StarBrightness(f);
            c.a = 1f;
            starMat.color = c;
            homeMat.color = new Color(0.35f, 0.6f, 1f) * (float)s.HomeInsolationFactor + new Color(0f, 0f, 0f, 1f);

            angle += Time.unscaledDeltaTime * 0.2f;
            var sys = s.System;
            float rs = Radius(sys.SourceOrbitM), rh = Radius(sys.HomeOrbitM);
            source.localPosition = new Vector3(Mathf.Cos(angle * 4.15f) * rs, 0f, Mathf.Sin(angle * 4.15f) * rs);
            home.localPosition = new Vector3(Mathf.Cos(angle) * rh, 0f, Mathf.Sin(angle) * rh);
            SetRadius(homeOrbit, rh);   // a stage started from a planet has that planet's orbit
            SetRadius(swarmRing, Radius(s.SwarmOrbitM));
            // the collectors re-emit what they catch as heat: a faint warm glow that grows with f
            Color ring = s.HotWarning ? new Color(1f, 0.47f, 0.41f) : Color.Lerp(new Color(1f, 0.78f, 0.36f), new Color(1f, 0.5f, 0.25f), (float)f);
            swarmRing.widthMultiplier = 0.7f + 1.3f * (float)f;
            ring.a = Mathf.Clamp(0.08f + 0.92f * (float)f / (float)StellarStage.DysonShare, 0.08f, 1f);
            swarmRing.startColor = swarmRing.endColor = ring;
        }
    }
}
