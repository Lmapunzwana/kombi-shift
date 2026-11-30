using System;
using System.Collections.Generic;
using System.Linq;
using KombiShift2.City;
using KombiShift2.Traffic;
using UnityEngine;

namespace KombiShift2.Gameplay
{
    // A kombi crew working the Harare routes: the player or one of the AI drivers.
    [Serializable] public sealed class KombiCrew
    {
        public string name, plate; public RivalPersonality personality; public bool player;
        public float r, g, b;
        public float dayGross, dayCosts, weekTakeHome; public int dayPassengers, weekPassengers, daysOnTarget;
        public Color Colour => new(r, g, b);
        public float DayNet => dayGross - dayCosts;
    }
    [Serializable] public sealed class KombiDayLedger
    {
        public float gross, fuel, fines, repairs; public int trips, passengers;
        public float Costs => fuel + fines + repairs;
        public float Net => gross - Costs;
    }
    [Serializable] public sealed class KombiRouteRecord { public string route, label; public float net; public int delivered, day, week; public float minutes; }
    [Serializable] public sealed class KombiDayReport
    {
        public int day, week; public KombiDayLedger ledger; public float target, handedOver, takeHome; public bool metTarget, weekEnded; public string weekWinner;
        public List<KombiCrew> standings;
    }

    // "Daily Target": like a real Harare kombi crew, you hand the owner a fixed amount each day and
    // pay for diesel yourself; what is left is your pay. Named AI crews work the same routes and
    // are ranked with you in a weekly standings table. Saved locally (works offline and on WebGL).
    public static class KombiCareer
    {
        public const float OwnerTarget = 50f;          // US$ handed to the owner per working day
        public const float DieselPerLitre = 1.55f;     // US$ per litre (assumed 2026 pump price)
        public const float LitresPerKilometre = .12f;  // loaded Toyota Hiace, city driving
        public const float DayStartMinutes = 7f * 60f, DayEndMinutes = 20f * 60f;   // 07:00: full daylight from the first trip
        public const float GameMinutesPerSecond = 1f / 3f, TurnaroundMinutes = 15f;
        public const int DaysPerWeek = 6, RecordsPerRoute = 10;
        const string Key = "KombiShift2.Career";

        [Serializable] sealed class State
        {
            public int day = 1, week = 1; public float clock = DayStartMinutes, reputation = 50f;
            public KombiDayLedger today = new(); public List<KombiCrew> crews = new();
            public List<KombiRouteRecord> records = new(); public List<string> champions = new();
        }
        static State state;
        static State S { get { if (state == null) Load(); return state; } }

        public static int Day => S.day;
        public static int Week => S.week;
        public static float ClockMinutes => S.clock;
        public static KombiDayLedger Today => S.today;
        // Word of mouth: regulars wait for a crew that drives smoothly. 0-100; queues range from 80% to 120%.
        public static float Reputation => S.reputation;
        public static float ReputationDemand => Mathf.Lerp(.8f, 1.2f, S.reputation / 100f);
        public static IReadOnlyList<KombiCrew> Crews => S.crews;
        public static IReadOnlyList<string> Champions => S.champions;
        public static bool DayOver => S.clock >= DayEndMinutes;
        public static string Clock => $"{Mathf.FloorToInt(S.clock / 60f) % 24:00}:{Mathf.FloorToInt(S.clock % 60f):00}";
        // Harare peaks: into town early morning, out of town late afternoon.
        public static bool IsPeak => S.clock >= 6f * 60f && S.clock < 9f * 60f || S.clock >= 16.5f * 60f && S.clock < 19f * 60f;
        public static bool MorningFlow => S.clock < 12f * 60f;
        public static KombiStage CurrentStage => IsPeak ? KombiStage.RushHour : KombiStage.Morning;
        public static float FuelCost(float realKilometres) => Mathf.Max(0f, realKilometres) * LitresPerKilometre * DieselPerLitre;
        // Shown in the standings; the player row is always present.
        public static IEnumerable<KombiCrew> Standings => S.crews.OrderByDescending(c => c.weekTakeHome + c.DayNet - (c.dayGross > 0 ? OwnerTarget : 0f));

        // Waiting passengers at a stop: heavy with the commuter flow, light against it.
        public static int WaitingAt(CityTripDefinition trip, bool terminal)
        {
            if (terminal || trip == null) return 0;
            string hub = CityTripCatalog.Load().hub;
            bool withFlow = MorningFlow ? trip.destination == hub : trip.origin == hub;
            bool againstFlow = MorningFlow ? trip.origin == hub : trip.destination == hub;
            int people = IsPeak ? (withFlow ? 28 : againstFlow ? 10 : 18) : (withFlow ? 18 : againstFlow ? 12 : 14);
            return Mathf.Clamp(Mathf.RoundToInt(people * ReputationDemand), 8, 32);
        }

        // The AI crews physically on this trip (two share the corridor; at least one is aggressive).
        public static KombiCrew[] RoadCrews(string routeId, int count)
        {
            var ai = S.crews.Where(c => !c.player).ToList();
            if (ai.Count == 0) return Array.Empty<KombiCrew>();
            int seed = Mathf.Abs((routeId ?? "").GetHashCode() ^ (S.day * 7919) ^ (S.week * 104729));
            var picked = new List<KombiCrew>();
            var aggressive = ai.Where(c => c.personality == RivalPersonality.Aggressive).ToList();
            if (aggressive.Count > 0) picked.Add(aggressive[seed % aggressive.Count]);
            for (int i = 0; picked.Count < Mathf.Min(count, ai.Count); i++) { var c = ai[(seed / 3 + i) % ai.Count]; if (!picked.Contains(c)) picked.Add(c); }
            return picked.ToArray();
        }

        // Called once when a trip ends (completed, timed out or abandoned).
        public static void RecordTrip(CityTripDefinition trip, float happiness, float gross, float fines, float repairs, float fuel, int delivered,
            float seconds, bool completed, IReadOnlyList<(KombiCrew crew, int passengers, float gross)> rivals)
        {
            if (Application.isBatchMode || trip == null) return;
            var s = S; var me = s.crews.First(c => c.player);
            s.today.gross += gross; s.today.fines += fines; s.today.repairs += repairs; s.today.fuel += fuel;
            s.today.trips++; s.today.passengers += delivered;
            me.dayGross += gross; me.dayCosts += fines + repairs + fuel; me.dayPassengers += delivered;
            float minutes = seconds * GameMinutesPerSecond + TurnaroundMinutes;
            // Crews on the road are credited with what they actually carried; the rest work other corridors.
            var onRoad = new HashSet<KombiCrew>();
            if (rivals != null) foreach (var r in rivals)
                {
                    if (r.crew == null) continue; onRoad.Add(r.crew);
                    r.crew.dayGross += r.gross; r.crew.dayPassengers += r.passengers; r.crew.dayCosts += FuelCost(trip.realKilometres);
                }
            var random = new System.Random(s.day * 31 + s.week * 977 + s.today.trips * 13);
            foreach (var crew in s.crews)
            {
                if (crew.player || onRoad.Contains(crew)) continue;
                // About US$8 an hour gross for a working crew; aggressive drivers earn more but less reliably.
                float rate = crew.personality == RivalPersonality.Aggressive ? 9f : crew.personality == RivalPersonality.Competitive ? 8f : 6.5f;
                float spread = crew.personality == RivalPersonality.Aggressive ? .45f : .25f;
                float earned = rate * minutes / 60f * (1f + spread * (float)(random.NextDouble() * 2 - 1));
                crew.dayGross += earned; crew.dayCosts += earned * .18f; crew.dayPassengers += Mathf.RoundToInt(earned / 1.4f);
            }
            s.clock = Mathf.Min(DayEndMinutes + 60f, s.clock + minutes);
            // Happy riders (70% is neutral) build reputation; rough driving costs it.
            if (happiness >= 0f && delivered > 0) s.reputation = Mathf.Clamp(s.reputation + (happiness - 70f) / 6f, 0f, 100f);
            if (completed)
            {
                float net = gross - fines - repairs - fuel;
                s.records.Add(new KombiRouteRecord { route = trip.id, label = trip.origin + " → " + trip.destination, net = net, delivered = delivered, day = s.day, week = s.week, minutes = minutes });
                var keep = s.records.Where(x => x.route == trip.id).OrderByDescending(x => x.net).Skip(RecordsPerRoute).ToList();
                foreach (var drop in keep) s.records.Remove(drop);
            }
            Save();
        }

        public static IEnumerable<KombiRouteRecord> Records(string routeId) => S.records.Where(x => x.route == routeId).OrderByDescending(x => x.net);

        // Hand over to the owner, settle every crew's day and roll the week.
        public static KombiDayReport EndDay()
        {
            var s = S; var me = s.crews.First(c => c.player);
            var report = new KombiDayReport { day = s.day, week = s.week, ledger = s.today, target = OwnerTarget };
            report.handedOver = Mathf.Clamp(s.today.Net, 0f, OwnerTarget);
            report.takeHome = s.today.Net - OwnerTarget; report.metTarget = s.today.Net >= OwnerTarget;
            // AI crews who did not drive with you still worked a full day.
            var random = new System.Random(s.day * 53 + s.week * 7);
            foreach (var crew in s.crews)
            {
                if (!crew.player)
                {
                    float remaining = Mathf.Max(0f, DayEndMinutes - s.clock);
                    float rate = crew.personality == RivalPersonality.Aggressive ? 9f : 8f;
                    float earned = rate * remaining / 60f * (float)(.8 + random.NextDouble() * .4);
                    crew.dayGross += earned; crew.dayCosts += earned * .18f;
                }
                float net = crew.dayGross - crew.dayCosts;
                crew.weekTakeHome += net - OwnerTarget; crew.weekPassengers += crew.dayPassengers;
                if (net >= OwnerTarget) crew.daysOnTarget++;
                crew.dayGross = crew.dayCosts = 0f; crew.dayPassengers = 0;
            }
            report.standings = s.crews.OrderByDescending(c => c.weekTakeHome).Select(Clone).ToList();
            s.day++; s.clock = DayStartMinutes; s.today = new KombiDayLedger();
            if (s.day > DaysPerWeek)
            {
                var winner = s.crews.OrderByDescending(c => c.weekTakeHome).First();
                report.weekEnded = true; report.weekWinner = winner.name;
                s.champions.Insert(0, $"Week {s.week}: {winner.name} (${winner.weekTakeHome:0.00})");
                foreach (var crew in s.crews) { crew.weekTakeHome = 0f; crew.weekPassengers = 0; crew.daysOnTarget = 0; }
                s.week++; s.day = 1;
            }
            Save(); return report;
        }

        static KombiCrew Clone(KombiCrew c) => JsonUtility.FromJson<KombiCrew>(JsonUtility.ToJson(c));
        public static void ResetCareer() { PlayerPrefs.DeleteKey(Key); state = null; Load(); }
        static void Save() { PlayerPrefs.SetString(Key, JsonUtility.ToJson(state)); PlayerPrefs.Save(); }
        static void Load()
        {
            try { state = JsonUtility.FromJson<State>(PlayerPrefs.GetString(Key, "")); } catch (ArgumentException) { state = null; }
            state ??= new State();
            if (state.crews == null || state.crews.Count == 0) state.crews = DefaultCrews();
            state.today ??= new KombiDayLedger(); state.records ??= new List<KombiRouteRecord>(); state.champions ??= new List<string>();
            if (state.clock < DayStartMinutes) state.clock = DayStartMinutes;   // saves from before the 07:00 start
        }
        static List<KombiCrew> DefaultCrews() => new()
        {
            new KombiCrew { name = "You", plate = "AFG 2026", player = true, personality = RivalPersonality.Competitive, r = .21f, g = .79f, b = .85f },
            new KombiCrew { name = "Tendai Moyo", plate = "ACX 4471", personality = RivalPersonality.Aggressive, r = .95f, g = .35f, b = .22f },
            new KombiCrew { name = "Farai Chikore", plate = "ADB 1093", personality = RivalPersonality.Competitive, r = .35f, g = .6f, b = 1f },
            new KombiCrew { name = "Blessing Ncube", plate = "AEK 7720", personality = RivalPersonality.Aggressive, r = .96f, g = .8f, b = .2f },
            new KombiCrew { name = "Tatenda Mutasa", plate = "ABR 3358", personality = RivalPersonality.Competitive, r = .62f, g = .4f, b = .95f },
            new KombiCrew { name = "Nyasha Dube", plate = "AFA 6612", personality = RivalPersonality.Aggressive, r = .3f, g = .85f, b = .45f },
        };
    }
}
