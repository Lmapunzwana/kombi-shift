using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace KombiShift2.Weather
{
    public enum KombiWeather
    {
        Clear,
        Cloudy,
        LightRain,
        HeavyRain,
        Thunderstorm,
        MorningFog,
        Dusty
    }

    /// <summary>
    /// Asset-independent weather state and vehicle-surface integration. Imported
    /// particle and audio prefabs can be assigned later without changing gameplay code.
    /// </summary>
    public sealed class KombiWeatherController : MonoBehaviour
    {
        [Header("State")]
        [SerializeField] private KombiWeather initialWeather = KombiWeather.Clear;
        [SerializeField, Min(0.1f)] private float transitionDuration = 8f;
        [SerializeField] private bool enableDebugWeatherKeys = true;

        [Header("Optional imported effects")]
        [SerializeField] private ParticleSystem rain;
        [SerializeField] private ParticleSystem fog;
        [SerializeField] private ParticleSystem dust;
        [SerializeField] private AudioSource rainAudio;
        [SerializeField] private AudioSource windAudio;
        [SerializeField] private AudioSource thunderAudio;
        [SerializeField] private Light lightningFlash;

        [Header("Vehicle")]
        [SerializeField] private GameObject playerVehicle;

        private readonly Dictionary<Component, float> wheelGrip = new();
        private Light sun;
        private KombiWeather currentWeather;
        private WeatherValues current;
        private WeatherValues target;
        private float transitionProgress = 1f;
        private float nextLightningTime;

        public KombiWeather CurrentWeather => currentWeather;
        // Time of day (minutes after midnight). Follows the career clock and advances while the shift runs.
        public float ClockMinutes { get; private set; } = 7f * 60f;
        public float Daylight { get; private set; } = 1f;
        public string Clock => $"{Mathf.FloorToInt(ClockMinutes / 60f) % 24:00}:{Mathf.FloorToInt(ClockMinutes % 60f):00}";
        private KombiShift2.Gameplay.KombiShiftGameDirector director;
        private float nextWeatherChange;
        private bool warnedDark, warnedRain;
        private ParticleSystem builtRain;
        private Transform rainRig;
        private static readonly int WetnessId = Shader.PropertyToID("_KombiWetness");
        private Color ambientSky, ambientEquator, ambientGround; private bool ambientCaptured;
        public float Wetness { get; private set; }

        private readonly struct WeatherValues
        {
            public readonly Color fogColor;
            public readonly float fogStart;
            public readonly float fogEnd;
            public readonly float sunIntensity;
            public readonly float ambientIntensity;
            public readonly float rainRate;
            public readonly float fogRate;
            public readonly float dustRate;
            public readonly float wetness;
            public readonly float grip;
            public readonly float wind;

            public WeatherValues(Color fogColor, float fogStart, float fogEnd, float sunIntensity,
                float ambientIntensity, float rainRate, float fogRate, float dustRate,
                float wetness, float grip, float wind)
            {
                this.fogColor = fogColor;
                this.fogStart = fogStart;
                this.fogEnd = fogEnd;
                this.sunIntensity = sunIntensity;
                this.ambientIntensity = ambientIntensity;
                this.rainRate = rainRate;
                this.fogRate = fogRate;
                this.dustRate = dustRate;
                this.wetness = wetness;
                this.grip = grip;
                this.wind = wind;
            }
        }

        public void SetPlayerVehicle(GameObject value)
        {
            playerVehicle = value;
            CacheWheelGrip();
        }

        private void Awake()
        {
            foreach (Light light in FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (light.type == LightType.Directional && (sun == null || light.intensity > sun.intensity))
                    sun = light;
            }
            BuildMissingEffects();
            if (lightningFlash != null) lightningFlash.enabled = false;
            CacheWheelGrip();
            currentWeather = initialWeather;
            current = ValuesFor(initialWeather);
            target = current;
            Apply(current);
        }

        private void Start()
        {
            director = FindFirstObjectByType<KombiShift2.Gameplay.KombiShiftGameDirector>();
            // The trip starts at the career clock; the old direct scenarios use a fixed morning or evening.
            bool career = KombiShift2.City.CityTripSession.Active;
            ClockMinutes = career ? KombiShift2.Gameplay.KombiCareer.ClockMinutes
                : KombiShift2.Gameplay.KombiChallenge.Selected == KombiShift2.Gameplay.KombiStage.RushHour ? 17f * 60f : 7f * 60f;
            var weather = SeasonalWeather(currentWeather, true);
            currentWeather = weather; current = ValuesFor(weather); target = current; transitionProgress = 1f; Apply(current);
            nextWeatherChange = Time.time + UnityEngine.Random.Range(150f, 300f);
            Debug.Log($"KOMBI_WEATHER Start {weather} at {Clock} (month {DateTime.Now.Month}).");
        }

        private void Update()
        {
            bool running = director == null || (director.RaceStarted && !director.Paused && !director.Finished);
            if (running) ClockMinutes += Time.deltaTime * KombiShift2.Gameplay.KombiCareer.GameMinutesPerSecond;
            ApplyLighting(current);
            if (running && Time.time >= nextWeatherChange)
            {
                nextWeatherChange = Time.time + UnityEngine.Random.Range(180f, 360f);
                var next = SeasonalWeather(currentWeather, false);
                if (next != currentWeather) SetWeather(next);
            }
            Prompts();
            if (enableDebugWeatherKeys && Input.GetKeyDown(KeyCode.F5))
            {
                int count = Enum.GetValues(typeof(KombiWeather)).Length;
                SetWeather((KombiWeather)(((int)currentWeather + 1) % count));
            }

            if (transitionProgress < 1f)
            {
                transitionProgress = Mathf.Min(1f, transitionProgress + Time.deltaTime / transitionDuration);
                current = Lerp(current, target, Mathf.SmoothStep(0f, 1f, transitionProgress));
                Apply(current);
            }

            UpdateLightning();
        }

        public void SetWeather(KombiWeather weather)
        {
            currentWeather = weather;
            target = ValuesFor(weather);
            transitionProgress = 0f;
            nextLightningTime = Time.time + UnityEngine.Random.Range(4f, 10f);
            Debug.Log($"KOMBI_WEATHER Transitioning to {weather}.");
        }

        private void Apply(WeatherValues values)
        {
            RenderSettings.fog = values.fogEnd < 1500f;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = values.fogStart;
            RenderSettings.fogEndDistance = values.fogEnd;
            ApplyLighting(values);
            Wetness = values.wetness;
            Shader.SetGlobalFloat(WetnessId, values.wetness);

            SetParticleRate(rain, values.rainRate);
            SetParticleRate(fog, values.fogRate);
            SetParticleRate(dust, values.dustRate);
            SetAudio(rainAudio, Mathf.InverseLerp(0f, 1800f, values.rainRate) * .55f);
            SetAudio(windAudio, values.wind * .35f);
            ApplyWheelGrip(values.grip);
        }

        private static void SetParticleRate(ParticleSystem system, float rate)
        {
            if (system == null) return;
            ParticleSystem.EmissionModule emission = system.emission;
            emission.rateOverTime = rate;
            if (rate > 0.01f && !system.isPlaying) system.Play();
            else if (rate <= 0.01f && system.isPlaying) system.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        private static void SetAudio(AudioSource source, float volume)
        {
            if (source == null) return;
            source.volume = Mathf.Clamp01(volume);
            if (source.volume > 0.01f && !source.isPlaying) source.Play();
            else if (source.volume <= 0.01f && source.isPlaying) source.Stop();
        }

        // Harare (17.8 S): sunrise about 05:35 in December and 06:35 in June; the sun passes almost
        // overhead in summer and low in the north in winter. Light, colour, fog and ambience follow it.
        private void ApplyLighting(WeatherValues values)
        {
            float month = DateTime.Now.Month, hours = ClockMinutes / 60f % 24f;
            float season = Mathf.Cos(2f * Mathf.PI * (month - 12f) / 12f);
            float sunrise = 6.08f - .5f * season, sunset = 18.08f + .5f * season;
            float declination = -23.44f * Mathf.Cos(2f * Mathf.PI * (month * 30.4f - 15f + 10f) / 365f);
            float noonElevation = 90f - Mathf.Abs(-17.8f - declination);
            float day = Mathf.InverseLerp(sunrise, sunset, hours);
            float elevation = hours > sunrise && hours < sunset ? noonElevation * Mathf.Sin(Mathf.PI * day) : -12f;
            // East at sunrise, west at sunset, passing north (winter) or south (high summer) at noon.
            float noonAzimuth = declination < -17.8f ? 180f : 0f;
            float azimuth = Mathf.Lerp(90f, 270f, day); if (noonAzimuth == 0f) azimuth = Mathf.Lerp(90f, -90f, day);
            Daylight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-4f, 14f, elevation));
            if (sun != null)
            {
                sun.transform.rotation = Quaternion.Euler(Mathf.Max(elevation, 2f), azimuth + 180f, 0f);
                float warm = 1f - Mathf.InverseLerp(4f, 30f, elevation);
                sun.color = Color.Lerp(new Color(1f, .97f, .92f), new Color(1f, .6f, .36f), warm);
                sun.intensity = values.sunIntensity * Daylight;
            }
            float ambient = values.ambientIntensity * Mathf.Lerp(.22f, 1f, Daylight);
            RenderSettings.ambientIntensity = ambient;
            // The scene uses tri-light ambience, which ignores ambientIntensity: scale its colours instead.
            if (!ambientCaptured) { ambientSky = RenderSettings.ambientSkyColor; ambientEquator = RenderSettings.ambientEquatorColor; ambientGround = RenderSettings.ambientGroundColor; ambientCaptured = true; }
            float scale = ambient / 1.15f; Color night = new(.55f, .65f, 1f);
            RenderSettings.ambientSkyColor = ambientSky * scale * Color.Lerp(night, Color.white, Daylight);
            RenderSettings.ambientEquatorColor = ambientEquator * scale * Color.Lerp(night, Color.white, Daylight);
            RenderSettings.ambientGroundColor = ambientGround * scale;
            RenderSettings.fogColor = values.fogColor * Mathf.Lerp(.18f, 1f, Daylight);
        }

        // Seasonal weather for Harare from the real calendar month and the time of day.
        private KombiWeather SeasonalWeather(KombiWeather now, bool first)
        {
            int month = DateTime.Now.Month; float hour = ClockMinutes / 60f % 24f;
            if (!first && UnityEngine.Random.value < .45f) return now;      // weather tends to persist
            (KombiWeather w, float p)[] table;
            if (month >= 11 || month <= 3)          // rainy season: afternoon storms
                table = hour >= 13f && hour < 19f
                    ? new[] { (KombiWeather.Clear, .1f), (KombiWeather.Cloudy, .25f), (KombiWeather.LightRain, .25f), (KombiWeather.HeavyRain, .2f), (KombiWeather.Thunderstorm, .2f) }
                    : hour < 9f
                        ? new[] { (KombiWeather.Clear, .35f), (KombiWeather.Cloudy, .3f), (KombiWeather.MorningFog, .15f), (KombiWeather.LightRain, .2f) }
                        : new[] { (KombiWeather.Clear, .35f), (KombiWeather.Cloudy, .4f), (KombiWeather.LightRain, .25f) };
            else if (month <= 5)                    // end of the rains
                table = new[] { (KombiWeather.Clear, .55f), (KombiWeather.Cloudy, .3f), (KombiWeather.LightRain, .15f) };
            else if (month <= 7)                    // cool, dry winter: misty mornings
                table = hour < 9f ? new[] { (KombiWeather.Clear, .55f), (KombiWeather.MorningFog, .35f), (KombiWeather.Cloudy, .1f) }
                    : new[] { (KombiWeather.Clear, .8f), (KombiWeather.Cloudy, .2f) };
            else                                    // hot, dry and dusty before the rains
                table = new[] { (KombiWeather.Clear, .55f), (KombiWeather.Dusty, .3f), (KombiWeather.Cloudy, .15f) };
            float roll = UnityEngine.Random.value, sum = 0f;
            foreach (var (w, p) in table) { sum += p; if (roll <= sum) return w; }
            return table[0].w;
        }

        private void Prompts()
        {
            if (director == null || !director.RaceStarted || director.Finished) return;
            var lights = director.Vehicle != null ? director.Vehicle.GetComponentInChildren<KombiShift2.Vehicle.KombiVehicleAccessories>() : null;
            if (!warnedDark && Daylight < .35f && lights != null && !lights.LightsOn) { warnedDark = true; director.Announce("It is getting dark: press L (d-pad up) for headlights."); }
            if (!warnedRain && current.rainRate > 200f && lights != null && !lights.WipersOn) { warnedRain = true; director.Announce("Rain: press V (d-pad right) for wipers. Wet roads need longer braking."); }
            if (Daylight > .6f) warnedDark = false; if (current.rainRate < 50f) warnedRain = false;
        }

        private void LateUpdate()
        {
            var view = Camera.main;
            if (rainRig != null && view != null) rainRig.position = view.transform.position + Vector3.up * 14f + view.transform.forward * 6f;
        }

        // Rain, wind, thunder and a lightning flash are built in code when the scene has none assigned.
        private void BuildMissingEffects()
        {
            if (rain == null)
            {
                var go = new GameObject("Rain"); rainRig = go.transform;
                builtRain = rain = go.AddComponent<ParticleSystem>();
                var main = rain.main; main.loop = true; main.startLifetime = 1.1f; main.startSpeed = 22f; main.startSize = new ParticleSystem.MinMaxCurve(.018f, .03f);
                main.maxParticles = 5000; main.simulationSpace = ParticleSystemSimulationSpace.World; main.startColor = new Color(.78f, .84f, .92f, .38f);
                var shape = rain.shape; shape.shapeType = ParticleSystemShapeType.Box; shape.scale = new Vector3(44f, 1f, 44f); shape.rotation = new Vector3(90f, 0f, 0f);
                var emission = rain.emission; emission.rateOverTime = 0f;
                var renderer = go.GetComponent<ParticleSystemRenderer>(); renderer.renderMode = ParticleSystemRenderMode.Stretch; renderer.lengthScale = 5f; renderer.velocityScale = .02f;
                renderer.material = new Material(Shader.Find("Sprites/Default")) { name = "Rain drops" };
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rain.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
            if (rainAudio == null) rainAudio = Loop("Rain sound", NoiseClip("Rain", 2f, .55f, .9f));
            if (windAudio == null) windAudio = Loop("Wind sound", NoiseClip("Wind", 3f, .02f, .5f));
            if (thunderAudio == null)
            {
                thunderAudio = gameObject.AddComponent<AudioSource>(); thunderAudio.playOnAwake = false; thunderAudio.spatialBlend = 0f; thunderAudio.volume = .8f;
                thunderAudio.clip = ThunderClip();
            }
            if (lightningFlash == null)
            {
                var go = new GameObject("Lightning flash"); go.transform.SetParent(transform, false); go.transform.rotation = Quaternion.Euler(60f, 30f, 0f);
                lightningFlash = go.AddComponent<Light>(); lightningFlash.type = LightType.Directional; lightningFlash.color = new Color(.85f, .9f, 1f); lightningFlash.shadows = LightShadows.None;
            }
        }

        private AudioSource Loop(string name, AudioClip clip)
        {
            var source = gameObject.AddComponent<AudioSource>(); source.clip = clip; source.loop = true; source.playOnAwake = false; source.spatialBlend = 0f; source.volume = 0f; return source;
        }

        // Filtered noise: high "brightness" gives rain hiss, low gives wind rumble.
        private static AudioClip NoiseClip(string name, float seconds, float brightness, float gain)
        {
            const int rate = 22050; int length = (int)(rate * seconds); var data = new float[length];
            var random = new System.Random(name.GetHashCode()); float low = 0f, slow = 0f;
            for (int i = 0; i < length; i++)
            {
                float white = (float)(random.NextDouble() * 2 - 1);
                low += (white - low) * brightness; slow += ((float)random.NextDouble() - slow) * .0004f;
                float drops = random.NextDouble() < .002 * brightness ? white * 1.5f : 0f;
                float fade = Mathf.Min(1f, Mathf.Min(i, length - i) / (rate * .05f));      // seamless loop
                data[i] = Mathf.Clamp((low * (brightness > .1f ? .6f : 3f) * (.6f + slow) + drops) * gain * fade, -1f, 1f);
            }
            var clip = AudioClip.Create(name, length, 1, rate, false); clip.SetData(data, 0); return clip;
        }

        private static AudioClip ThunderClip()
        {
            const int rate = 22050; int length = rate * 4; var data = new float[length];
            var random = new System.Random(7); float low = 0f;
            for (int i = 0; i < length; i++)
            {
                float t = i / (float)rate; low += ((float)(random.NextDouble() * 2 - 1) - low) * .02f;
                float envelope = Mathf.Exp(-t * 1.1f) * (t < .08f ? t / .08f : 1f) * (1f + .6f * Mathf.Sin(t * 9f));
                data[i] = Mathf.Clamp(low * 6f * envelope, -1f, 1f);
            }
            var clip = AudioClip.Create("Thunder", length, 1, rate, false); clip.SetData(data, 0); return clip;
        }

        private void UpdateLightning()
        {
            if (currentWeather != KombiWeather.Thunderstorm || Time.time < nextLightningTime) return;
            nextLightningTime = Time.time + UnityEngine.Random.Range(5f, 15f);
            if (lightningFlash != null)
            {
                lightningFlash.enabled = true;
                lightningFlash.intensity = UnityEngine.Random.Range(2.5f, 5f);
                Invoke(nameof(EndLightningFlash), 0.12f);
            }
            if (thunderAudio != null)
            {
                thunderAudio.pitch = UnityEngine.Random.Range(0.9f, 1.08f);
                thunderAudio.PlayDelayed(UnityEngine.Random.Range(0.4f, 1.8f));
            }
        }

        private void EndLightningFlash()
        {
            if (lightningFlash != null) lightningFlash.enabled = false;
        }

        private void CacheWheelGrip()
        {
            wheelGrip.Clear();
            if (playerVehicle == null) return;
            foreach (Component component in playerVehicle.GetComponentsInChildren<Component>(true))
            {
                if (component == null || component.GetType().Name != "RCCP_WheelCollider") continue;
                MemberInfo member = FindGripMember(component.GetType());
                if (TryReadFloat(component, member, out float value)) wheelGrip[component] = value;
            }
        }

        private void ApplyWheelGrip(float multiplier)
        {
            foreach (KeyValuePair<Component, float> entry in wheelGrip)
            {
                if (entry.Key == null) continue;
                WriteFloat(entry.Key, FindGripMember(entry.Key.GetType()), entry.Value * multiplier);
            }
        }

        private static MemberInfo FindGripMember(Type type)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            return type.GetField("grip", flags) as MemberInfo ?? type.GetProperty("grip", flags);
        }

        private static bool TryReadFloat(object targetObject, MemberInfo member, out float value)
        {
            value = 1f;
            if (member is FieldInfo field && field.FieldType == typeof(float))
            {
                value = (float)field.GetValue(targetObject);
                return true;
            }
            if (member is PropertyInfo property && property.PropertyType == typeof(float) && property.CanRead)
            {
                value = (float)property.GetValue(targetObject);
                return true;
            }
            return false;
        }

        private static void WriteFloat(object targetObject, MemberInfo member, float value)
        {
            if (member is FieldInfo field && field.FieldType == typeof(float)) field.SetValue(targetObject, value);
            else if (member is PropertyInfo property && property.PropertyType == typeof(float) && property.CanWrite) property.SetValue(targetObject, value);
        }

        private static WeatherValues Lerp(WeatherValues from, WeatherValues to, float t) => new(
            Color.Lerp(from.fogColor, to.fogColor, t),
            Mathf.Lerp(from.fogStart, to.fogStart, t), Mathf.Lerp(from.fogEnd, to.fogEnd, t),
            Mathf.Lerp(from.sunIntensity, to.sunIntensity, t), Mathf.Lerp(from.ambientIntensity, to.ambientIntensity, t),
            Mathf.Lerp(from.rainRate, to.rainRate, t), Mathf.Lerp(from.fogRate, to.fogRate, t),
            Mathf.Lerp(from.dustRate, to.dustRate, t), Mathf.Lerp(from.wetness, to.wetness, t),
            Mathf.Lerp(from.grip, to.grip, t), Mathf.Lerp(from.wind, to.wind, t));

        private static WeatherValues ValuesFor(KombiWeather weather) => weather switch
        {
            KombiWeather.Cloudy => new(new Color(.55f, .59f, .63f), 180f, 700f, .72f, .82f, 0f, 2f, 0f, 0f, 1f, .25f),
            KombiWeather.LightRain => new(new Color(.48f, .53f, .57f), 90f, 480f, .55f, .68f, 650f, 5f, 0f, .55f, .88f, .4f),
            KombiWeather.HeavyRain => new(new Color(.40f, .45f, .50f), 45f, 280f, .38f, .55f, 1300f, 10f, 0f, .9f, .76f, .65f),
            KombiWeather.Thunderstorm => new(new Color(.30f, .34f, .39f), 25f, 190f, .22f, .42f, 1800f, 18f, 0f, 1f, .68f, 1f),
            KombiWeather.MorningFog => new(new Color(.68f, .71f, .72f), 8f, 120f, .48f, .72f, 0f, 24f, 0f, .15f, .94f, .1f),
            KombiWeather.Dusty => new(new Color(.69f, .57f, .42f), 30f, 240f, .85f, .74f, 0f, 2f, 38f, 0f, .84f, .8f),
            _ => new(new Color(.66f, .73f, .78f), 280f, 900f, 1.25f, 1.15f, 0f, 0f, 0f, 0f, 1f, .08f)
        };
    }
}
