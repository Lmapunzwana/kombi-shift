using System;
using KombiShift2.City;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using KombiShift2.Traffic;
using KombiShift2.Vehicle;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KombiShift2.Gameplay
{
    public sealed class KombiShiftGameDirector : MonoBehaviour
    {
        [SerializeField] private RCCP_CarController vehicle;
        [SerializeField] private Transform[] stops;
        [SerializeField] private float stopRadius = 10f;
        [SerializeField] private float shiftSeconds = 600f;
        private int stopIndex;
        private int passengers;
        private float earnings;
        public float GrossEarnings {get;private set;}
        public int RepairExpenses {get;private set;}
        private float timeRemaining;
        private bool finished;
        private bool success;
        private bool paused;
        private bool servicing;
        // Why the shift was lost (shown on the result screen), and the countdown before the start.
        private string failReason = "";
        private float startAt;
        private int routeTarget = -1;
        private float nextTimeWarning = 60f;
        private float raceStartedAt;
        private bool warnedOutLoaded;
        private int leftBehind;
        public int LeftBehind => leftBehind;
        // Crazy Taxi-style time bonuses: a short clock that good driving extends.
        public const float BoardingBonus = 3f, DeliveryBonus = 8f;
        private PassengerStation loggedStop;
        // Stars earned this run and whether they beat the route's best.
        public int StarsEarned { get; private set; }
        public bool NewBestStars { get; private set; }
        public int RouteDifficulty => CareerActive ? Mathf.Clamp(CityTripSelection.Selected.difficulty, 1, 5) : 1;
        private string noticeText; private float noticeUntil;
        private string notice { get => !RaceStarted || Time.time < noticeUntil ? noticeText : ""; set { noticeText = value; noticeUntil = Time.time + 7f; } }
        private PassengerStation[] stations;
        private RivalKombiAI[] rivals;
        private KombiPassengerCabin cabin;
        private readonly List<StationPassenger> onboard = new();
        private GUIStyle title, body, resultText, mapLabel;
        private Transform[] routePath;
        private readonly List<Vector3> driven = new();
        private float nextTrailSample, playerFlipped, playerStuck;
        private Texture2D mapPixel;
        public void SetRoutePath(Transform[] points) { routePath = points; }
        // Daily Target career: distance actually driven pays for diesel; every trip is recorded once.
        private float odometer; private Vector3 lastOdometerPosition; private bool reachedTerminal, careerRecorded;
        private KombiCrew[] roadCrews = Array.Empty<KombiCrew>();
        public bool CareerActive => CityTripSession.Active && CityTripSelection.Selected != null;
        public float RealKilometresDriven => CareerActive ? CityTripSelection.Selected.RealKilometres(odometer) : 0f;
        public float FuelSpent => CareerActive ? KombiCareer.FuelCost(RealKilometresDriven) : 0f;
        public KombiCrew CrewOf(RivalKombiAI rival) { int i = rivals == null ? -1 : Array.IndexOf(rivals, rival); return i >= 0 && i < roadCrews.Length ? roadCrews[i] : null; }
        // The stop the player is currently heading for; aggressive rivals race for it.
        public PassengerStation PlayerTargetStation
        {
            get
            {
                if (stations == null || stations.Length == 0 || vehicle == null) return null;
                Vector3 target = CurrentTarget; PassengerStation best = null; float distance = float.MaxValue;
                foreach (var s in stations) { if (s == null) continue; float d = (s.ServicePoint.position - target).sqrMagnitude; if (d < distance) { distance = d; best = s; } }
                return best;
            }
        }
        [SerializeField] private List<PassengerTrip> trips = new();
        [SerializeField] private float requestRadius = 90f, missedStopPenalty = 20f;
        [SerializeField] private int missedStopXP = 10;
        private int delivered;
        private float nextTripSample;
        private AudioSource serviceAudio;
        private AudioClip requestTone;
        public IReadOnlyList<PassengerTrip> Trips => trips;
        public KombiServiceQuality Quality { get; private set; }
        public KombiVehicleCondition Condition { get; private set; }
        public KombiTrafficLaw Law { get; private set; }
        public float Happiness => trips.Where(x => x.state != TripState.Completed).Select(x => x.happiness).DefaultIfEmpty(100f).Average();
        public int Delivered => delivered;
        public float DeliveredHappiness => trips.Where(x => x.state == TripState.Completed).Select(x => x.happiness).DefaultIfEmpty(-1f).Average();
        public string DropRequest => trips.Any(x => x.requested && x.state != TripState.Completed) ? "STOP REQUESTED - " + stations[trips.First(x => x.requested && x.state != TripState.Completed).destination].name : "";
        public bool AtServicePoint => stations != null && stations.Any(x => x != null && Vector3.Distance(vehicle.transform.position, x.ServicePoint.position) < stopRadius);
        public bool TrySpend(int amount) { if (amount < 0 || earnings < amount) return false; earnings -= amount; RepairExpenses += amount; return true; }
        public void DeductFine(int amount) => earnings -= Mathf.Max(0, amount);
        public event Action<PassengerTrip> TripChanged;
        public void Announce(string message) { notice = message; }

        public event Action<float> OnFareEarned;
        public event Action<bool> OnPauseChanged;
        public event Action<bool> OnShiftFinished;
        public KombiStage Stage { get; private set; }
        public bool Success => finished && success;
        // City trips: carry more than an average crew's share of everyone waiting (TotalDemand / kombis),
        // so the rivals out-loading you loses the trip. Direct scene runs keep the stage setting.
        public int MinimumPassengers => routeTarget >= 0 ? routeTarget : CityTripSession.Active && CityTripSession.TotalDemand == 0 ? CityTripSelection.DeliveryTarget : KombiChallenge.MinimumPassengers(Stage);
        public string FailReason => failReason;
        // People still at pickup stops (not yet aboard any kombi).
        public int StrandedPassengers => stations == null ? 0 : stations.Where(s => s != null && !s.Terminal).Sum(s => s.StrandedCount);
        public PassengerStation StrandedStop => stations?.FirstOrDefault(s => s != null && !s.Terminal && s.StrandedCount > 0);
        public int RivalsStillWorking => rivals == null ? 0 : rivals.Count(r => r != null && r.isActiveAndEnabled && !r.FinishedTrip);
        public float CountdownRemaining => RaceStarted ? 0f : Mathf.Max(0f, startAt - Time.time);
        public float Duration => shiftSeconds;
        public float StoppingRadius => stopRadius;
        public string DestinationName => CityTripSession.Active && CityTripSelection.Selected != null ? CityTripSelection.Selected.destination : "Mbare";
        public void SetPaused(bool value)
        {
            if (finished || paused == value) return;
            paused = value; Time.timeScale = paused ? 0f : 1f;
            OnPauseChanged?.Invoke(paused);
        }
        public void ReturnToMenu() { RecordCareerTrip(false); Time.timeScale = 1f; SceneManager.LoadScene("KombiMainMenu"); }
        public void RestartShift() { RecordCareerTrip(false); Time.timeScale = 1f; SceneManager.LoadScene(SceneManager.GetActiveScene().name); }
        // After arriving at a terminal the kombi is parked there: the next trip starts from the Trip Market.
        public bool CanReplay => !(CareerActive && reachedTerminal);
        // Next: back to the route map so the player chooses the next trip (Morning success moves on to Rush Hour).
        public void NextStage() { if (success && Stage == KombiStage.Morning) KombiChallenge.Selected = KombiStage.RushHour; KombiShift2.UI.KombiMainMenu.OpenMarketOnLoad = true; ReturnToMenu(); }
        public static float LoadRequestedAt = -1f;
        // Automated win/lose tests (KombiOutcomeTest): nothing is saved to the career, stars or location.
        public static bool OutcomeTest;
        public void TestSetTimeRemaining(float seconds) { if (OutcomeTest) timeRemaining = Mathf.Max(0f, seconds); }
        public void TestSetTarget(int target) { if (OutcomeTest) routeTarget = Mathf.Max(1, target); }
        // Screen captures only: show the result screen without ending the run or saving anything.
        public void TestShowResult(bool won, int stars, string reason)
        { if (!OutcomeTest) return; finished = true; success = won; StarsEarned = stars; failReason = reason ?? ""; }
        public RCCP_CarController Vehicle => vehicle;
        public int CurrentStop => stopIndex;
        public int StopCount => stops?.Length ?? 0;
        public int Passengers => onboard.Count;
        public float Earnings => earnings;
        public float TimeRemaining => timeRemaining;
        public bool Paused => paused;
        public bool Finished => finished;
        public bool Servicing => servicing;
        public bool Alighting => servicing && trips.Any(t=>t.state==TripState.Alighting);
        public PassengerStation[] Stations => stations;
        public RivalKombiAI[] Rivals => rivals;
        public bool RaceStarted { get; private set; }
        public int RivalsFinished => rivals == null ? 0 : rivals.Count(x => x != null && x.FinishedTrip);
        public int RivalPassengers =>rivals == null ? 0 : rivals.Sum(x => x != null ? x.PassengersTaken : 0);
        public string Notice => servicing ? (trips.Any(x => x.state == TripState.Alighting) ? "ALIGHTING - KEEP THE KOMBI STOPPED" : "BOARDING - KEEP THE KOMBI STOPPED") : notice;
        public Vector3 CurrentTarget {
            get {
                var request = trips.Where(x => x.requested && x.state != TripState.Completed).OrderBy(x => Vector3.SqrMagnitude(stations[x.destination].ServicePoint.position - vehicle.transform.position)).FirstOrDefault();
                if (request != null) return stations[request.destination].ServicePoint.position;
                if (StopCount == 0) return transform.position;
                int index = Mathf.Min(stopIndex, StopCount - 1);
                if (index == StopCount - 1 && onboard.Count == 0 && StrandedStop != null) return StrandedStop.ServicePoint.position;
                return stations != null && index < stations.Length && stations[index] != null
                    ? stations[index].ServicePoint.position : stops[index].position;
            }
        }
        public void Configure(RCCP_CarController player, Transform[] routeStops, float serviceRadius = -1f) { vehicle = player; stops = routeStops; if(serviceRadius>0){stopRadius=serviceRadius;requestRadius=250f;} }
        float FareForTrip(int origin,int destination)
        {
            if(!CityTripSession.Active)return KombiStageSettings.Load(Stage)!=null?KombiStageSettings.Load(Stage).fare:2;
            var route=CityTripSelection.Selected;var graph=CityRoadNetwork.Active;
            float distance=graph.Length(graph.FindPath(route.stopNodes[origin],route.stopNodes[destination]));
            return route.Fare(distance,Stage);
        }

        private void Start()
        {
            Time.timeScale = 1f;
            Application.backgroundLoadingPriority = ThreadPriority.BelowNormal;   // back to normal once the shift is loaded
            Stage = KombiChallenge.Selected;
            int treesRemoved = CityPresentationCleanup.Apply(CityRoadNetwork.Active);
            if (LoadRequestedAt >= 0f) { Debug.Log($"KOMBI_LOAD shift ready in {Time.realtimeSinceStartup - LoadRequestedAt:0.00} s (road trees hidden: {treesRemoved})"); LoadRequestedAt = -1f; }
            shiftSeconds = CityTripSession.Active ? CityTripSession.SelectedDuration : KombiChallenge.Seconds(Stage);
            timeRemaining = shiftSeconds;
            var stageSettings = KombiStageSettings.Load(Stage);
            var traffic = FindObjectsByType<KombiTrafficVehicle>(FindObjectsSortMode.None);
            Array.Sort(traffic, (a,b) => string.CompareOrdinal(a.name,b.name));
            float fraction = stageSettings != null ? stageSettings.trafficFraction : Stage == KombiStage.Morning ? .6f : 1f;
            for (int i = Mathf.CeilToInt(traffic.Length * fraction); i < traffic.Length; i++) traffic[i].gameObject.SetActive(false);
            cabin = vehicle != null ? vehicle.GetComponent<KombiPassengerCabin>() : null;
            stations = stops == null ? Array.Empty<PassengerStation>() : stops.Select(x => x != null ? x.GetComponent<PassengerStation>() : null).ToArray();
            rivals = FindObjectsByType<RivalKombiAI>(FindObjectsSortMode.None);
            if (CareerActive) roadCrews = KombiCareer.RoadCrews(CityTripSelection.Selected.id, rivals.Length);
            for (int i = 0; i < rivals.Length; i++)
            {
                var crew = i < roadCrews.Length ? roadCrews[i] : null;
                Color paint = i % 2 == 0 ? new Color(.95f,.35f,.22f) : new Color(.35f,.6f,1f);
                // Every rival crew on the road is ruthless: no rules, no giving way, only passengers.
                rivals[i].name = rivals[i].name.Replace("\u2014", "-");   // scene names saved with a long dash
                if (crew != null) rivals[i].name = "Rival Kombi - " + crew.name;
                rivals[i].SetPersonality(RivalPersonality.Aggressive, paint);
                // Rival chatter stays in the HUD rival list; only a direct challenge interrupts the player's notice.
                rivals[i].ActivityChanged += (rival, activity) => { if (activity.StartsWith("Racing you")) Announce(rival.name.Replace("Rival Kombi - ", "") + ": " + activity); };
                // Harder routes: faster rivals (+7% per difficulty level).
                rivals[i].SetChallenge(KombiChallenge.RivalSpeed(Stage) * (1f + .07f * (RouteDifficulty - 1)), KombiChallenge.RivalDelay(Stage));
            }
            if (CityTripSession.Active && CityTripSession.TotalDemand > 0)
            {
                int kombis = rivals.Length + 1, total = CityTripSession.TotalDemand;
                // A fair share of everyone waiting (Rush Hour asks for two more).
                int share = Mathf.CeilToInt(total / (float)kombis) + (Stage == KombiStage.RushHour ? 2 : 0);
                routeTarget = Mathf.Clamp(share, 1, Mathf.Max(1, total - rivals.Length * 4));
                // A route with only the rank to load from: a full kombi is the most anyone can carry.
                if (StopCount <= 2 && cabin != null) routeTarget = Mathf.Min(routeTarget, cabin.Seats.Length);
            }
            startAt = Time.time + 8f;   // time to read the rules card; ENTER skips to the last 3 s
            KombiShift2.UI.KombiDriverControls.Ensure(this);
            KombiShift2.UI.KombiPauseMenu.Ensure(this);
            Quality = vehicle.GetComponent<KombiServiceQuality>() ?? vehicle.gameObject.AddComponent<KombiServiceQuality>(); Quality.Configure(this);
            Condition = vehicle.GetComponent<KombiVehicleCondition>() ?? vehicle.gameObject.AddComponent<KombiVehicleCondition>(); Condition.Configure(this);
            Law = vehicle.GetComponent<KombiTrafficLaw>() ?? vehicle.gameObject.AddComponent<KombiTrafficLaw>(); Law.Configure(this);
            serviceAudio = gameObject.AddComponent<AudioSource>(); serviceAudio.spatialBlend = 0f;
            requestTone = AudioClip.Create("Passenger request bell", 11025, 1, 22050, false);
            var samples = new float[11025];
            for (int n = 0; n < samples.Length; n++) samples[n] = Mathf.Sin(n * 2f * Mathf.PI * 660f / 22050f) * .12f * (1f - n / (float)samples.Length);
            requestTone.SetData(samples, 0);
            Quality.Changed += (message, xp) => { notice = message + $"  XP {xp:+0;-0;0}"; serviceAudio.PlayOneShot(requestTone, .45f); };
            notice = $"{KombiChallenge.Name(Stage)} - carry {MinimumPassengers}+ of the {(CityTripSession.TotalDemand > 0 ? CityTripSession.TotalDemand.ToString() : "waiting")} passengers to {DestinationName} and leave no one at the stops.";
        }

        private void Update()
        {
            // While paused, KombiPauseMenu handles navigation, back and the confirmed restart.
            if (!finished && KombiInput.PausePressed) SetPaused(!paused);
            if (KombiInput.RestartPressed && finished && CanReplay) { RestartShift(); return; }
            // ENTER = the primary button on the result screen: retry after a loss, next route after a win.
            if (finished && KombiInput.ConfirmPressed) { if (!success && CanReplay) RestartShift(); else NextStage(); return; }
            if (finished && KombiInput.BackPressed) { ReturnToMenu(); return; }
            if (paused || finished || vehicle == null || StopCount == 0) return;
            // Like a race start: the clock and the rivals wait for the player's first throttle press.
            // All three kombis wait at the rank for the countdown, then load from the same queue.
            if (!RaceStarted)
            {
                if (Time.time < startAt && !Application.isBatchMode)
                {
                    if (KombiInput.ConfirmPressed && startAt - Time.time > 3f) startAt = Time.time + 3f;
                    noticeText = $"{KombiChallenge.Name(Stage)}: carry {MinimumPassengers}+ ({MinimumPassengers + 3}+ for 2 stars, {MinimumPassengers + 6}+ for 3), leave no one at the stops, reach {DestinationName} in {Mathf.CeilToInt(shiftSeconds / 60f)} min.  Starting in {Mathf.CeilToInt(startAt - Time.time)}…";
                    return;
                }
                RaceStarted = true; raceStartedAt = Time.time;
                notice = $"GO! Race the rivals to {(stations != null && stations.Length > 0 && stations[0] != null ? stations[0].name : "the rank")} - first kombi there loads first.";
            }
            timeRemaining = Mathf.Max(0f, timeRemaining - Time.deltaTime);
            Vector3 travelled = vehicle.transform.position - lastOdometerPosition; travelled.y = 0f;
            if (lastOdometerPosition != Vector3.zero && travelled.magnitude < 30f) odometer += travelled.magnitude;
            lastOdometerPosition = vehicle.transform.position;
            // Recovery: upside down for 2 s, or pressing W for 5 s without moving -> back onto the road.
            playerFlipped = CityRoadRecovery.IsFlipped(vehicle.transform) ? playerFlipped + Time.deltaTime : 0f;
            bool pushing = KombiInput.ThrottleHeld;
            playerStuck = pushing && !servicing && vehicle.absoluteSpeed < 1f ? playerStuck + Time.deltaTime : 0f;
            if ((playerFlipped > 2f || playerStuck > 5f) && CityRoadRecovery.Place(vehicle.GetComponent<Rigidbody>(), vehicle.transform.forward))
            { playerFlipped = playerStuck = 0f; notice = "Kombi recovered back onto the road."; }
            if (KombiInput.ResetPressed) ResetOntoRoad();
            // Record the path actually driven for the end-of-shift route map.
            if (Time.time >= nextTrailSample)
            {
                nextTrailSample = Time.time + .5f;
                Vector3 here = vehicle.transform.position;
                if (driven.Count == 0 || (driven[^1] - here).sqrMagnitude > 9f) driven.Add(here);
            }
            if (timeRemaining <= 0f) { Lose($"Time ran out before the trip was finished. {StrandedPassengers} passengers still waiting at the stops."); return; }
            if (timeRemaining <= nextTimeWarning) { notice = $"{Mathf.CeilToInt(nextTimeWarning)} seconds left!"; nextTimeWarning = nextTimeWarning > 30f ? 30f : -1f; }
            if (Condition != null && Condition.Health <= 10.01f) { Lose("Kombi written off: too many crashes."); return; }
            if (!servicing && routeTarget > 0)
            {
                int stillPossible = delivered + onboard.Count + (stations == null ? 0 : stations.Where(s => s != null && !s.Terminal).Sum(s => s.WaitingCount));
                // Not an instant loss any more: a warning, and the trip is decided at the terminal.
                if (stillPossible < routeTarget && !warnedOutLoaded) { warnedOutLoaded = true; notice = $"The rivals have taken most passengers: at most {stillPossible} left for you (target {routeTarget}). Fight for every one!"; }
            }
            if (KombiInput.RepairPressed) RequestRepair();
            if (Time.time >= nextTripSample) { SampleTrips(); nextTripSample = Time.time + .5f; }
            if (servicing) return;
            // The selected terminal remains a valid destination even after skipped pickups.
            if(CityTripSession.Active)
            {
                var terminal=stations.FirstOrDefault(s=>s!=null&&s.Terminal);
                if(terminal!=null&&vehicle.absoluteSpeed<2f&&(terminal.InBay(vehicle.transform)||terminal.MatchesApproach(vehicle.transform)&&Vector3.Distance(vehicle.transform.position,terminal.ServicePoint.position)<stopRadius))
                {ArriveAtTerminal(terminal);return;}
            }
            // Drop-off service is independent of pickup progression and reservations.
            foreach (var drop in stations)
            {
                if (drop == null || drop.Terminal || !trips.Any(x => x.state != TripState.Completed && (stations[x.destination] == drop || x.missed))) continue;
                if (vehicle.absoluteSpeed < 2f && drop.InBay(vehicle.transform))
                { StartCoroutine(AlightAt(drop, false)); return; }
            }
            // A full vehicle must deliver instead of waiting forever at another pickup.
            if (cabin != null && onboard.Count >= cabin.Seats.Length)
                stopIndex = CityTripSession.Active ? trips.Where(t=>t.state!=TripState.Completed).Select(t=>t.destination).DefaultIfEmpty(StopCount-1).Min() : StopCount - 1;
            while (stopIndex < StopCount - 1 && stations[stopIndex] != null && ((!stations[stopIndex].HasWaiting && !stations[stopIndex].Reserved && !trips.Any(x => x.destination == stopIndex && x.state != TripState.Completed)) || DrivenPast(stations[stopIndex])))
            {
                if (stations[stopIndex].HasWaiting && DrivenPast(stations[stopIndex])) notice = $"You drove past {stations[stopIndex].WaitingCount} waiting at {stations[stopIndex].name}. Someone must still collect them.";
                else notice = "Next stop - rivals can take waiting passengers.";
                stopIndex++;
            }
            var station = stations[stopIndex];
            if (station == null || cabin == null) return;
            Vector3 distance = vehicle.transform.position - station.ServicePoint.position; distance.y = 0f;
            bool inBay = station.InBay(vehicle.transform) || station.DoubleParked(vehicle.transform);
            // Coaching on the way in, like bus sims: which way to adjust before the kombi stops.
            if (!inBay && distance.magnitude < 25f && vehicle.absoluteSpeed < 20f && (station.HasWaiting || station.Terminal))
            { string hint = station.ApproachHint(vehicle.transform); if (hint.Length > 0) notice = hint; }
            if (vehicle.absoluteSpeed >= 2f) { loggedStop = null; return; }
            // One log line per stop the player halts near: shows why loading did or did not start.
            if (distance.magnitude < 25f && loggedStop != station)
            {
                loggedStop = station;
                Vector3 h = vehicle.transform.forward; h.y = 0f;
                Debug.Log($"KOMBI_STOP player halted at {station.name}: along {station.Along(vehicle.transform):0.0} m, lateral {Vector3.Dot(vehicle.transform.position - station.ServicePoint.position, station.ServicePoint.right):0.0} m, heading match {Vector3.Dot(h.normalized, Vector3.ProjectOnPlane(station.ServicePoint.forward, Vector3.up).normalized):0.00}, inBay {inBay}, waiting {station.WaitingCount}, stranded {station.StrandedCount}, onboard {onboard.Count}");
            }
            var bay = inBay ? station : stations.FirstOrDefault(s => s != null && !s.Terminal && (s.InBay(vehicle.transform) || s.DoubleParked(vehicle.transform)));
            if (bay == null) return;
            if (bay.Terminal) { ArriveAtTerminal(bay); return; }
            if (onboard.Count >= cabin.Seats.Length) { notice = "Kombi full - drop riders off before loading more."; return; }
            if (bay.HasWaiting) StartCoroutine(Board(bay));
            else if (bay.Reserved) notice = "A rival is loading the last passengers here.";
        }

        // Past the stop along its kerb line (and still near it), so it is now behind the kombi.
        private bool DrivenPast(PassengerStation station)
        {
            if (station == null || station.Terminal) return false;
            Vector3 d = vehicle.transform.position - station.ServicePoint.position; d.y = 0f;
            Vector3 heading = vehicle.transform.forward; heading.y = 0f;
            return station.Along(vehicle.transform) > 8f && d.magnitude < 45f && Vector3.Dot(heading.normalized, Vector3.ProjectOnPlane(station.ServicePoint.forward, Vector3.up).normalized) > .3f;
        }

        private IEnumerator Board(PassengerStation station)
        {
            servicing = true;
            yield return station.Board(vehicle.transform, cabin.Doorway, cabin.Seats, onboard.Count,
                person => {
                    onboard.Add(person); passengers++; timeRemaining += BoardingBonus;
                    int origin = Array.IndexOf(stations, station);
                    int destination = PickDestination(origin);
                    var trip = new PassengerTrip { fare = FareForTrip(origin,destination), passenger = person, boardingStation = origin, destination = destination, boardedAt = Time.time };
                    trips.Add(trip); TripChanged?.Invoke(trip);
                },
                () => !finished && vehicle != null && station.CanLoadFrom(vehicle.transform) && vehicle.absoluteSpeed < 2f);
            servicing = false;
            notice = station.HasWaiting ? "Stop fully to finish boarding." : "Passengers aboard. Continue to the next stop.";
        }

        // Riders want different stops: the first rider of the shift goes to the next stop (teaching stop requests);
        // after that, more head for the terminal at peak, the rest spread over the stops ahead.
        private int PickDestination(int origin)
        {
            int last = StopCount - 1;
            var ahead = new List<int>();
            for (int i = origin + 1; i < last; i++) if (stations[i] != null) ahead.Add(i);
            if (ahead.Count == 0) return last;
            if (passengers == 1) return ahead[0];
            float toTerminal = Stage == KombiStage.RushHour ? .55f : .4f;
            return UnityEngine.Random.value < toTerminal ? last : ahead[UnityEngine.Random.Range(0, ahead.Count)];
        }

        private void SampleTrips()
        {
            foreach (var trip in trips)
            {
                if (trip.state == TripState.Completed || trip.state == TripState.Alighting) continue;
                float distance = Vector3.Distance(vehicle.transform.position, stations[trip.destination].ServicePoint.position);
                if (trip.Request(distance, requestRadius))
                { notice = $"Passenger requests drop-off: {stations[trip.destination].name} - {Mathf.RoundToInt(distance)} m"; serviceAudio.PlayOneShot(requestTone); TripChanged?.Invoke(trip); }
                if (trip.CheckMissed(distance, CityTripSession.Active?45f:requestRadius))
                { Quality.Apply("missed:" + trip.passenger.GetEntityId(), "Passenger: You missed my stop! Stop at a nearby station.", 0f, -missedStopXP, 0f); trip.Adjust(20f - missedStopPenalty); TripChanged?.Invoke(trip); }
                if (Time.time - trip.boardedAt > trip.patienceSeconds)
                    Quality.Apply("waiting", "Passenger: We have been waiting too long.", -3f, -1, 30f);
            }
        }

        private IEnumerator DropOff(PassengerStation station)
        {
            yield return AlightAt(station, true);
            if (!finished && onboard.Count == 0) EvaluateAtTerminal();
        }

        private void ArriveAtTerminal(PassengerStation terminal)
        {
            if (onboard.Count > 0) { StartCoroutine(DropOff(terminal)); return; }
            EvaluateAtTerminal();
        }

        // Win: every rider delivered, no one left at any stop, and at least the target carried.
        // Arriving while people still wait at the stops does not end the trip; ENTER gives up (a loss).
        private void EvaluateAtTerminal()
        {
            int stranded = StrandedPassengers;
            if (stranded > 0)
            {
                var stop = StrandedStop; int working = RivalsStillWorking;
                notice = $"{stranded} passengers still waiting at {stop.name}. The trip is not finished until every stop is empty - " +
                         (working > 0 ? $"go back for them or wait for the {working} rival kombi(s). " : "go back for them. ") +
                         (delivered >= MinimumPassengers ? "ENTER ends the trip now (max 1 star)." : "ENTER gives up (loss).");
                if (KombiInput.EndTripPressed)
                {
                    leftBehind = stranded;
                    if (delivered >= MinimumPassengers) CompleteAtTerminal(true, "");
                    else CompleteAtTerminal(false, $"Trip abandoned with {stranded} passengers left at the stops and {delivered}/{MinimumPassengers} delivered.");
                }
                return;
            }
            if (delivered >= MinimumPassengers) CompleteAtTerminal(true, "");
            else CompleteAtTerminal(false, $"The rivals out-worked you: {delivered} delivered, target {MinimumPassengers} (rivals carried {RivalPassengers}).");
        }

        private void CompleteAtTerminal(bool won, string reason)
        {
            // Only a win moves the kombi on to this terminal (and opens the next route); after a loss the
            // player replays the same route from the same rank, like a race career.
            if (CityTripSession.Active && won && !OutcomeTest) { CityTripSelection.CurrentLocation = CityTripSelection.Selected.destination; reachedTerminal = true; }
            if (won) Finish(true); else Lose(reason);
        }

        private void Lose(string reason) { if (finished) return; failReason = reason; Finish(false); }

        private IEnumerator AlightAt(PassengerStation station, bool terminal)
        {
            servicing = true;
            var leaving = trips.Where(x => x.state != TripState.Completed && (terminal || stations[x.destination] == station || x.missed)).OrderBy(x=>Vector3.Distance(x.passenger.transform.position,cabin.Doorway.position)).ToArray();
            int departure=0;
            foreach(var trip in leaving)
            {
                if(finished || vehicle.absoluteSpeed>=2f)break;
                var arrival=station.ClaimArrival(trip.passenger,out bool seatedAtDestination);
                trip.state=TripState.Alighting;
                trip.passenger.LeaveAt(arrival,seatedAtDestination,cabin.Doorway,departure++*.55f);
            }
            foreach (var trip in leaving)
            {
                if(trip.state!=TripState.Alighting)continue;
                var person = trip.passenger;
                while (!finished && person != null && person.State != PassengerState.Delivered) yield return null;
                if (finished) break;
                trip.state = TripState.Completed; trip.Adjust(trip.missed ? 0f : 5f);
                onboard.Remove(person); delivered++; timeRemaining += DeliveryBonus; notice = $"Delivered! +{DeliveryBonus:0} s"; earnings += trip.fare; GrossEarnings += trip.fare; OnFareEarned?.Invoke(trip.fare);
                Quality.Apply("delivery:" + person.GetEntityId(), trip.missed ? "Passenger delivered at a recovery stop." : "Passenger: Thank you for the safe arrival!", 0f, trip.missed ? 2 : 10, 0f);
                TripChanged?.Invoke(trip);
            }
            servicing = false;
            notice = "Drop-off complete. Continue the shift. T repairs at stops.";
        }

        private void OnDestroy() { if (requestTone != null) Destroy(requestTone); }

        // Manual reset (Backspace / d-pad down / on-screen button) when wedged or facing the wrong way; costs 10 s like a tow.
        public void ResetOntoRoad()
        {
            if (paused || finished || vehicle == null || !RaceStarted) return;
            if (servicing || vehicle.absoluteSpeed >= 8f) { notice = "Slow down below 8 km/h to reset onto the road."; return; }
            if (CityRoadRecovery.Place(vehicle.GetComponent<Rigidbody>(), vehicle.transform.forward))
            { timeRemaining = Mathf.Max(0f, timeRemaining - 10f); notice = "Kombi reset onto the road (−10 s)."; }
        }
        public void RequestRepair()
        {
            if (paused || finished || Condition == null) return;
            notice = Condition.Repair() ? "Vehicle repaired." : $"Repair at a stop, below 2 km/h: ${Condition.RepairPrice}";
        }

        private void RecordCareerTrip(bool completed)
        {
            if (careerRecorded || !CareerActive || !RaceStarted || OutcomeTest) return;
            careerRecorded = true;
            var trip = CityTripSelection.Selected;
            float averageFare = StopCount > 1 ? FareForTrip(0, StopCount - 1) : trip.minFare;
            var results = new List<(KombiCrew crew, int passengers, float gross)>();
            if (rivals != null) for (int i = 0; i < rivals.Length; i++)
                if (rivals[i] != null && i < roadCrews.Length) results.Add((roadCrews[i], rivals[i].PassengersTaken, rivals[i].PassengersTaken * averageFare));
            KombiCareer.RecordTrip(trip, DeliveredHappiness, GrossEarnings, Law != null ? Law.TotalFines : 0, RepairExpenses, FuelSpent, delivered, shiftSeconds - timeRemaining, completed, results);
        }

        private void Finish(bool completed)
        {
            if (finished) return;
            success = completed; finished = true;
            if (CareerActive)
            {
                StarsEarned = KombiStars.Rate(success, delivered, MinimumPassengers, shiftSeconds > 0f ? timeRemaining / shiftSeconds : 0f);
                // Leaving people at the stops costs stars (like Bus Simulator's left-behind penalty).
                if (leftBehind > 0) StarsEarned = Mathf.Min(StarsEarned, 1);
                NewBestStars = !OutcomeTest && KombiStars.Record(CityTripSelection.Selected.id, StarsEarned);
            }
            if (success)
            {
                earnings += Mathf.RoundToInt(timeRemaining * .08f);
                if (!OutcomeTest) KombiChallenge.SaveBest(Stage, Mathf.RoundToInt(earnings));
            }
            RecordCareerTrip(reachedTerminal);
            if (vehicle != null) RCCP.SetControl(vehicle, false);
            foreach (var rival in rivals) if (rival != null) rival.StopForShiftEnd();
            Time.timeScale = 0f;
            OnShiftFinished?.Invoke(success);
        }

        private void OnGUI()
        {
            if (!RaceStarted && !finished && CountdownRemaining > 0f) { DrawRulesCard(); return; }
            if (!paused && !finished) return;
            title ??= new GUIStyle(GUI.skin.label) { fontSize = 26, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            body ??= new GUIStyle(GUI.skin.label) { fontSize = 17, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            title.normal.textColor = body.normal.textColor = Color.white;
            if (finished) { DrawResultScreen(); return; }
            // The pause screen is drawn by KombiPauseMenu.
        }

        // Pre-race briefing: a centred column over the dimmed street. Route, one line of facts, the three
        // star goals, and the countdown. No boxes, no paragraphs, nothing moving.
        private void DrawRulesCard()
        {
            var previous = KombiShift2.UI.KombiUI.Begin(out float w, out float h);
            KombiShift2.UI.KombiUI.Dim(.6f);
            var trip = CityTripSession.Active ? CityTripSelection.Selected : null;
            var centre = new GUIStyle(KombiShift2.UI.KombiUI.Heading) { alignment = TextAnchor.UpperCenter };
            var title = new GUIStyle(KombiShift2.UI.KombiUI.Huge) { alignment = TextAnchor.UpperCenter };
            var line = new GUIStyle(KombiShift2.UI.KombiUI.Body) { alignment = TextAnchor.UpperCenter };
            float y = h * .5f - 250f;
            string label = trip != null ? $"ROUTE {Array.FindIndex(KombiStars.Ordered(trip.origin), t => t.id == trip.id) + 1}   ·   LEVEL {RouteDifficulty}" : KombiChallenge.Name(Stage);
            KombiShift2.UI.KombiUI.Label(new Rect(0, y, w, 30), label, centre, KombiShift2.UI.KombiUI.Amber);
            KombiShift2.UI.KombiUI.Label(new Rect(0, y + 30, w, 90), (trip != null ? trip.Label : DestinationName).ToUpperInvariant(), title, KombiShift2.UI.KombiUI.Chalk);
            string clock = $"{Mathf.FloorToInt(shiftSeconds / 60f)}:{Mathf.FloorToInt(shiftSeconds % 60f):00}";
            KombiShift2.UI.KombiUI.Label(new Rect(0, y + 122, w, 30), $"Deliver {MinimumPassengers}   ·   {clock} on the clock   ·   {(rivals?.Length ?? 0)} rivals", line, KombiShift2.UI.KombiUI.Muted);

            // Star goals: stars, then one short line each, left-aligned in a narrow centred column.
            string[] goals = { $"Reach {DestinationName} with {MinimumPassengers} delivered", $"Deliver {MinimumPassengers + 3}", $"Deliver {MinimumPassengers + 6} with time to spare" };
            float left = w * .5f - 230f;
            for (int i = 0; i < 3; i++)
            {
                float row = y + 190 + i * 46;
                KombiStars.Draw(new Rect(left, row + 4, 84, 28), i + 1);
                KombiShift2.UI.KombiUI.Label(new Rect(left + 104, row, 380, 34), goals[i], KombiShift2.UI.KombiUI.Body, KombiShift2.UI.KombiUI.Chalk);
            }
            var count = new GUIStyle(KombiShift2.UI.KombiUI.Huge) { fontSize = 110, alignment = TextAnchor.UpperCenter };
            KombiShift2.UI.KombiUI.Label(new Rect(0, y + 340, w, 130), Mathf.CeilToInt(CountdownRemaining).ToString(), count, KombiShift2.UI.KombiUI.Amber);
            KombiShift2.UI.KombiUI.Label(new Rect(0, h - 56, w, 24), "ENTER  SKIP", new GUIStyle(KombiShift2.UI.KombiUI.Small) { alignment = TextAnchor.UpperCenter }, KombiShift2.UI.KombiUI.Muted);
            GUI.matrix = previous;
        }

        // Results: a static centred column. One header, the stars, one sentence, three numbers, the buttons.
        private void DrawResultScreen()
        {
            var previous = KombiShift2.UI.KombiUI.Begin(out float w, out float h);
            KombiShift2.UI.KombiUI.Dim(.75f);
            Color accent = success ? KombiShift2.UI.KombiUI.Amber : KombiShift2.UI.KombiUI.Fail;
            var centre = new GUIStyle(KombiShift2.UI.KombiUI.Heading) { alignment = TextAnchor.UpperCenter };
            var header = new GUIStyle(KombiShift2.UI.KombiUI.Huge) { fontSize = 96, alignment = TextAnchor.UpperCenter };
            var line = new GUIStyle(KombiShift2.UI.KombiUI.Body) { alignment = TextAnchor.UpperCenter };
            float y = h * .5f - 270f;
            KombiShift2.UI.KombiUI.Label(new Rect(0, y, w, 30), (CareerActive ? CityTripSelection.Selected.Label : DestinationName).ToUpperInvariant(), centre, KombiShift2.UI.KombiUI.Muted);
            KombiShift2.UI.KombiUI.Label(new Rect(0, y + 30, w, 110), success ? "TRIP COMPLETE" : "TRIP FAILED", header, accent);
            if (CareerActive) KombiStars.Draw(new Rect(w * .5f - 96f, y + 148, 192, 64), StarsEarned);
            string reason = success
                ? (leftBehind > 0 ? $"{leftBehind} passengers were left at the stops." : StarsEarned < 3 && CareerActive ? $"Deliver {(StarsEarned == 1 ? MinimumPassengers + 3 : MinimumPassengers + 6)} for the next star." : "A perfect run.")
                : !string.IsNullOrEmpty(failReason) ? failReason : $"Target missed: {delivered} of {MinimumPassengers}.";
            KombiShift2.UI.KombiUI.Label(new Rect(w * .5f - 400f, y + 228, 800, 56), reason, line, KombiShift2.UI.KombiUI.Chalk);

            // Three numbers.
            int left = Mathf.CeilToInt(timeRemaining);
            string[] values = { $"{delivered}/{MinimumPassengers}", $"{left / 60}:{left % 60:00}", $"${GrossEarnings:0}" };
            string[] captions = { "Delivered", "Time left", "Fares" };
            float colW = 200f, x0 = w * .5f - colW * 1.5f;
            var figure = new GUIStyle(KombiShift2.UI.KombiUI.Number) { alignment = TextAnchor.UpperCenter };
            var caption = new GUIStyle(KombiShift2.UI.KombiUI.Small) { alignment = TextAnchor.UpperCenter };
            for (int i = 0; i < 3; i++)
            {
                KombiShift2.UI.KombiUI.Label(new Rect(x0 + i * colW, y + 300, colW, 54), values[i], figure, i == 0 ? (delivered >= MinimumPassengers ? KombiShift2.UI.KombiUI.Win : KombiShift2.UI.KombiUI.Fail) : KombiShift2.UI.KombiUI.Chalk);
                KombiShift2.UI.KombiUI.Label(new Rect(x0 + i * colW, y + 354, colW, 22), captions[i].ToUpperInvariant(), caption, KombiShift2.UI.KombiUI.Muted);
            }

            // Buttons: one primary, then plain ones.
            string primary = success ? (CareerActive && KombiCareer.DayOver ? "End day" : "Next route") : CanReplay ? "Retry" : "Routes";
            float bw = 220f, by = y + 430, bx = w * .5f - (bw * 3f + 32f) * .5f;
            if (KombiShift2.UI.KombiUI.Button(new Rect(bx, by, bw, 52), primary, true)) { if (!success && CanReplay) RestartShift(); else NextStage(); }
            if (KombiShift2.UI.KombiUI.Button(new Rect(bx + bw + 16, by, bw, 52), success ? (CanReplay ? "Replay" : "Routes") : "Routes")) { if (success && CanReplay) RestartShift(); else NextStage(); }
            if (KombiShift2.UI.KombiUI.Button(new Rect(bx + (bw + 16) * 2, by, bw, 52), "Main menu")) ReturnToMenu();
            GUI.matrix = previous;
        }

        private void DrawRouteMap(Rect area)
        {
            if (mapPixel == null) { mapPixel = new Texture2D(1, 1); mapPixel.SetPixel(0, 0, Color.white); mapPixel.Apply(); }
            var planned = new List<Vector3>();
            if (routePath != null) foreach (var p in routePath) if (p != null) planned.Add(p.position);
            if (planned.Count < 2 && stations != null) foreach (var s in stations) if (s != null) planned.Add(s.ServicePoint.position);
            var all = new List<Vector3>(planned); all.AddRange(driven);
            if (vehicle != null) all.Add(vehicle.transform.position);
            Color previous = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, .65f); GUI.DrawTexture(area, mapPixel);
            if (all.Count < 2) { GUI.color = previous; return; }
            float minX = all.Min(p => p.x), maxX = all.Max(p => p.x), minZ = all.Min(p => p.z), maxZ = all.Max(p => p.z);
            float span = Mathf.Max(maxX - minX, maxZ - minZ, 1f) * 1.1f;
            float cx = (minX + maxX) * .5f, cz = (minZ + maxZ) * .5f;
            Vector2 ToMap(Vector3 w) => new(area.center.x + (w.x - cx) / span * area.width, area.center.y - (w.z - cz) / span * area.height);
            void Line(List<Vector3> points, Color colour, float thickness)
            {
                GUI.color = colour;
                for (int i = 1; i < points.Count; i++)
                {
                    Vector2 a = ToMap(points[i - 1]), b = ToMap(points[i]);
                    int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / (thickness * .6f)));
                    for (int s = 0; s <= steps; s++)
                    {
                        Vector2 p = Vector2.Lerp(a, b, s / (float)steps);
                        GUI.DrawTexture(new Rect(p.x - thickness * .5f, p.y - thickness * .5f, thickness, thickness), mapPixel);
                    }
                }
            }
            void Dot(Vector3 world, Color colour, float size, string label)
            {
                Vector2 p = ToMap(world); GUI.color = colour;
                GUI.DrawTexture(new Rect(p.x - size * .5f, p.y - size * .5f, size, size), mapPixel);
                if (!string.IsNullOrEmpty(label)) { GUI.color = Color.white; GUI.Label(new Rect(p.x + size * .6f, p.y - 9f, 120f, 18f), label, mapLabel); }
            }
            Line(planned, new Color(.75f, .75f, .75f, 1f), 4f);
            Line(driven, new Color(1f, .85f, .1f, 1f), 3f);
            if (stations != null)
                for (int i = 0; i < stations.Length; i++)
                {
                    var s = stations[i]; if (s == null) continue;
                    bool first = i == 0, last = s.Terminal;
                    Dot(s.ServicePoint.position, first ? Color.green : last ? Color.red : Color.white, first || last ? 11f : 8f, first ? "Start" : last ? destination() : (i).ToString());
                }
            if (vehicle != null) Dot(vehicle.transform.position, new Color(1f, .85f, .1f, 1f), 9f, "You");
            GUI.color = previous;
            string destination() => CityTripSession.Active ? CityTripSelection.Selected.destination : "Mbare";
        }
    }
}
