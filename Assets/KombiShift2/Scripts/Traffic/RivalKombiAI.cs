using System;
using KombiShift2.City;
using System.Collections;
using System.Collections.Generic;
using KombiShift2.Gameplay;
using KombiShift2.Vehicle;
using UnityEngine;

namespace KombiShift2.Traffic
{
    public enum RivalState { Cruise, ChasePassenger, PullIn, Boarding, Depart }
    [RequireComponent(typeof(Rigidbody), typeof(KombiPassengerCabin))]
    public sealed class RivalKombiAI : MonoBehaviour
    {
        [SerializeField] private Transform[] route;
        [SerializeField] private PassengerStation[] stations;
        [SerializeField] private float speed = 7.5f, departureDelay = 18f;
        [SerializeField] private RivalDrivingProfile profile = new();
        [SerializeField] private float laneWidth = 3.1f;
        private PassengerStation target;
        private KombiPassengerCabin cabin;
        private Rigidbody body;
        private WheelCollider[] wheels;
        private int routeIndex, destinationIndex, direction = 1;
        private float startedAt, nextEvaluation, nextDeparture, blockedTime;
        private bool shiftEnded;
        private CityRivalNavigation cityNavigation;
        private bool passing;
        private float passUntil,passOffset,nextPass,cityStoppedAt;
        private CityIntersection cityStop;
        private bool cityStopCompleted;
        private bool headingHome;
        private float nextHomeCheck, progressAt, forceUntil, junctionWaitStart, lastMovedAt, flippedSince;
        private bool waitingAtRed, queued;
        private float nextRoadCheck, offRoadSince, nextNoPathLog, reverseUntil, nextReverse, reverseSteer;
        private Vector3 movedAnchor;
        private void RecoverOntoRoad()
        {
            Vector3 heading = target != null ? target.ServicePoint.position - transform.position : transform.forward;
            if (Vector3.Dot(heading, transform.forward) > 0f && !CityRoadRecovery.IsFlipped(transform)) heading = transform.forward;
            float jump = target != null && FlatDistance(target.ServicePoint.position, transform.position) < 40f ? 6f : 18f;
            if (CityRoadRecovery.Place(body, heading, jump)) Say("Recovered back onto the road");
            flippedSince = 0f; lastMovedAt = Time.time; movedAnchor = transform.position; progressAt = Time.time; passing = false;
            if (cityNavigation != null) cityNavigation.Replan();
            routeIndex = NearestRouteIndex(transform.position);
        }
        private Vector3 progressAnchor;
        private KombiShiftGameDirector director;
        public bool FinishedTrip { get; private set; }
        private readonly RaycastHit[] obstacles = new RaycastHit[64];
        private readonly Collider[] congestion = new Collider[32];
        public int PassengersTaken { get; private set; }
        // What is directly ahead when the kombi is held up (diagnostics for logs and the tour).
        public string Blocker { get; private set; } = "";
        // Riders currently on board and the stop each one wants to get off at.
        private readonly Dictionary<StationPassenger, PassengerStation> riders = new();
        public int Onboard => riders.Count;
        private bool servicePass;
        private int Drops(PassengerStation station) { int n = 0; foreach (var r in riders) if (r.Key != null && r.Value == station) n++; return n; }
        private PassengerStation NextStopAhead()
        {
            PassengerStation best = null; float bestDistance = float.PositiveInfinity;
            foreach (var s in stations)
            {
                if (s == null) continue;
                float d = RouteDistance(NearestRouteIndex(s.ServicePoint.position));
                if (d > 25f && d < bestDistance) { bestDistance = d; best = s; }
            }
            return best != null ? best : Array.Find(stations, x => x != null && x.Terminal);
        }
        private PassengerStation PickDestination(PassengerStation from)
        {
            int start = Array.IndexOf(stations, from);
            var terminal = Array.Find(stations, x => x != null && x.Terminal);
            if (start < 0 || UnityEngine.Random.value < .35f) return terminal;
            var ahead = new List<PassengerStation>();
            for (int i = start + 1; i < stations.Length; i++) if (stations[i] != null) ahead.Add(stations[i]);
            return ahead.Count > 0 ? ahead[UnityEngine.Random.Range(0, ahead.Count)] : terminal;
        }
        public RivalState State { get; private set; }
        public PassengerStation Target => target;
        public float Speed => speed;
        public float DepartureDelay => departureDelay;
        public RivalDrivingProfile Profile => profile;
        public Color MarkerColor { get; private set; } = Color.cyan;
        public string Activity { get; private set; } = "Waiting for shift";
        public event Action<RivalKombiAI, string> ActivityChanged;
        public void Configure(Transform[] points, PassengerStation[] waitingStops, float delay, float cruisingSpeed)
        { route = points; stations = waitingStops; departureDelay = delay; speed = cruisingSpeed; }
        public void SetChallenge(float metresPerSecond, float delay) { speed = metresPerSecond; departureDelay = delay; }
        public void SetPersonality(RivalPersonality value, Color color)
        {
            profile = RivalDrivingProfile.For(value); MarkerColor = color;
            var block = new MaterialPropertyBlock();
            foreach (var renderer in GetComponentsInChildren<MeshRenderer>())
            {
                // Tint only pale body paint, preserving windows, wheels and shared assets.
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    var material = materials[i];
                    if (material == null || !material.HasProperty("_Color")) continue;
                    string n = material.name.ToLowerInvariant();
                    if (n.Contains("glass") || n.Contains("wheel") || n.Contains("tire") || n.Contains("light") || n.Contains("chrome")) continue;
                    if (material.color.grayscale < .4f) continue;
                    renderer.GetPropertyBlock(block, i); block.SetColor("_Color", color); renderer.SetPropertyBlock(block, i);
                }
            }
        }
        // At the start the rivals at the front of the rank load first.
        public void LoadNow(PassengerStation rank)
        {
            if (rank == null || State == RivalState.Boarding || !rank.HasWaiting || !rank.InBay(transform)) return;
            target = rank; destinationIndex = NearestRouteIndex(rank.ServicePoint.position);
            State = RivalState.Boarding; StartCoroutine(Collect());
        }
        public void StopForShiftEnd() { shiftEnded = true; if (target != null) target.Release(transform); Brake(); }
        private void Say(string text)
        {
            if (text != Activity) Debug.Log($"KOMBI_RIVAL {name} t={Time.timeSinceLevelLoad:0.0}s at {transform.position:F0} {body?.linearVelocity.magnitude * 3.6f:0} km/h: {text}");
            Activity = text; ActivityChanged?.Invoke(this, text);
        }
        private void Awake()
        {
            cabin = GetComponent<KombiPassengerCabin>(); body = GetComponent<Rigidbody>();
            body.isKinematic = false; body.useGravity = true; body.mass = 2200f;
            body.centerOfMass = new Vector3(0f, .45f, 0f); body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            wheels = new WheelCollider[4];
            for (int i = 0; i < 4; i++)
            {
                var mount = new GameObject("Rival physics wheel " + i); mount.transform.SetParent(transform, false);
                mount.transform.localPosition = new Vector3(i % 2 == 0 ? -.78f : .78f, .4f, i < 2 ? 1.35f : -1.35f);
                var wheel = mount.AddComponent<WheelCollider>(); wheel.radius = .34f; wheel.mass = 25f; wheel.suspensionDistance = .24f; wheel.ConfigureVehicleSubsteps(5f, 8, 12);
                var spring = wheel.suspensionSpring; spring.spring = 100000f; spring.damper = 8000f; spring.targetPosition = .5f; wheel.suspensionSpring = spring;
                wheels[i] = wheel;
            }
        }
        static PhysicsMaterial slick;
        private readonly Collider[] beside = new Collider[16];
        private void Start()
        {
            // Body panels slide off each other: frictionless with Minimum combine, so a side-swipe with the
            // player or another kombi never glues the two together (wheels keep their own grip).
            slick ??= new PhysicsMaterial("Kombi body (slides)") { dynamicFriction = 0f, staticFriction = 0f, frictionCombine = PhysicsMaterialCombine.Minimum, bounciness = .05f };
            foreach (var c in GetComponentsInChildren<Collider>()) if (!(c is WheelCollider) && !c.isTrigger) c.sharedMaterial = slick;
            routeIndex = NearestRouteIndex(transform.position); startedAt = Time.time;
            director = FindFirstObjectByType<KombiShiftGameDirector>();
            if(CityTripSession.Active)cityNavigation=gameObject.AddComponent<CityRivalNavigation>();
        }
        private void FixedUpdate()
        {
            bool waitingForStart = director != null && !director.RaceStarted;
            if (waitingForStart) startedAt = Time.time;
            if (waitingForStart || shiftEnded || route == null || route.Length < 2 || stations == null || Time.time - startedAt < departureDelay || State == RivalState.Boarding)
            { Brake(); return; }
            // Recovery: flipped for 2 s, or not moving for 15 s (60 s while waiting at a red light).
            if (CityRoadRecovery.IsFlipped(transform)) { if (flippedSince == 0f) flippedSince = Time.time; } else flippedSince = 0f;
            // Creeping does not count: at least 6 m every 15 s.
            if ((transform.position - movedAnchor).sqrMagnitude > 36f) { movedAnchor = transform.position; lastMovedAt = Time.time; }
            // Off the asphalt (verge, pavement, open ground) for 5 s: back onto the road.
            if (Time.time >= nextRoadCheck) { nextRoadCheck = Time.time + .5f; offRoadSince = CityRoadGeometry.OnRoad(transform.position) ? 0f : offRoadSince == 0f ? Time.time : offRoadSince; }
            if (offRoadSince > 0f && Time.time - offRoadSince > 5f) { offRoadSince = 0f; RecoverOntoRoad(); return; }
            if ((flippedSince > 0f && Time.time - flippedSince > 2f) || Time.time - lastMovedAt > (waitingAtRed || queued ? 60f : profile.ignoresRules ? 8f : 15f)) { RecoverOntoRoad(); return; }
            var terminal = Array.Find(stations, x => x != null && x.Terminal);
            bool checkHome = !headingHome && terminal != null && Time.time >= nextHomeCheck;
            if (checkHome) nextHomeCheck = Time.time + 1f;
            if (checkHome && ShouldHeadToTerminal(terminal))
            {
                headingHome = true;
                if (target != null && target != terminal) target.Release(transform);
                Say("Heading for " + terminal.name + " with " + Onboard + " passengers");
            }
            bool full = headingHome;
            if (full)
            {
                target = terminal;
                if (target == null) { CruiseRoute(); return; }
                destinationIndex = NearestRouteIndex(target.ServicePoint.position);
                State = RivalState.Depart;
                // At the terminal any stop near the bay counts: exact alignment is not required to drop off.
                float toBay = FlatDistance(target.ServicePoint.position, transform.position);
                if (toBay < 6f || (toBay < 12f && blockedTime > 3f) || ReadyToLoad(target))
                {
                    Brake();
                    if (body.linearVelocity.magnitude < 1f) FinishTrip();
                    return;
                }
            }
            else if (Time.time >= nextDeparture && (target == null || !(target.HasWaiting || Drops(target) > 0) || (target.Reserved && Drops(target) == 0) || Time.time >= nextEvaluation)) ChooseTarget();
            if (target == null) { State = RivalState.Cruise; CruiseRoute(); return; }
            float distance = FlatDistance(target.ServicePoint.position, transform.position);
            if (!full && ReadyToLoad(target))
            {
                Brake();
                if (body.linearVelocity.magnitude > .5f) return;
                if (full) { FinishTrip(); return; }
                State = RivalState.Boarding; StartCoroutine(Collect()); return;
            }
            if (Mathf.Abs(routeIndex - destinationIndex) <= 1 && distance < 10f)
            { if (!full) State = RivalState.PullIn; Drive(target.ServicePoint.position, Mathf.Min(2.4f, distance)); }
            else
            {
                if (!full) State = RivalState.ChasePassenger;
                FollowRoute();
            }
        }
        // In the stop's bay and either at the front or queued behind a vehicle standing at the stop:
        // a rank has room for several kombis, so the second and third in line load as well.
        private bool ReadyToLoad(PassengerStation stop)
        {
            if (stop == null) return false;
            if (stop.DoubleParked(transform)) return true;
            if (!stop.InBay(transform)) return false;
            if (stop.Along(transform) > -2.5f) return true;
            if (Clear(transform.position + Vector3.up, transform.forward, 9f, out var ahead)) return false;
            return ahead.rigidbody != null && ahead.rigidbody.linearVelocity.magnitude < 1f;
        }
        // Go to the terminal when full, when no passengers are left ahead, or when the clock says it is time to finish.
        private bool ShouldHeadToTerminal(PassengerStation terminal)
        {
            // Still worth stopping ahead: a stop where riders get off, or (with free seats) a waiting queue.
            bool demandAhead = false;
            foreach (var station in stations)
            {
                if (station == null || station.Terminal) continue;
                if (Drops(station) == 0 && !(station.HasWaiting && Onboard < cabin.Seats.Length)) continue;
                // In the city a stop behind is still reachable round the block: never go home empty while people wait.
                if (station == target || cityNavigation != null || !float.IsPositiveInfinity(RouteDistance(NearestRouteIndex(station.ServicePoint.position)))) { demandAhead = true; break; }
            }
            if (!demandAhead) return true;
            if (director == null) return false;
            int terminalIndex = NearestRouteIndex(terminal.ServicePoint.position);
            float distance = RouteDistance(terminalIndex);
            if (float.IsPositiveInfinity(distance)) distance = FlatDistance(transform.position, terminal.ServicePoint.position) * 1.5f;
            float eta = distance / Mathf.Max(3f, speed * profile.speedMultiplier * .55f);
            return director.TimeRemaining <= eta + 30f;
        }
        private void FinishTrip()
        {
            if (FinishedTrip) return;
            FinishedTrip = true; shiftEnded = true; Brake();
            if (target != null) target.Release(transform);
            Say("Reached " + (target != null ? target.name : "the terminal") + " - dropping off " + Onboard + " passengers");
            StartCoroutine(LeaveTerminal(target));
        }
        private IEnumerator LeaveTerminal(PassengerStation terminal)
        {
            // Passengers walk out through the door to the terminal, then the kombi clears the bay
            // so it never blocks the player's stop.
            var onboard = new List<StationPassenger>();
            foreach (var person in GetComponentsInChildren<StationPassenger>()) if (person.Boarded) onboard.Add(person);
            for (int i = 0; i < onboard.Count; i++)
            {
                Transform arrival = null; bool seated = false;
                if (terminal != null) arrival = terminal.ClaimArrival(onboard[i], out seated);
                onboard[i].LeaveAt(arrival != null ? arrival : terminal != null ? terminal.ServicePoint : null, seated, cabin.Doorway, i * .55f);
            }
            float deadline = Time.time + 6f + onboard.Count * .6f;
            while (Time.time < deadline && onboard.Exists(p => p != null && p.State != PassengerState.Delivered)) { Brake(); yield return null; }
            yield return new WaitForSeconds(1f);
            Say("Finished the trip and left the terminal");
            gameObject.SetActive(false);
        }
        private void CruiseRoute() => FollowRoute();
        private Rigidbody PlayerBody => director != null && director.Vehicle != null ? director.Vehicle.GetComponent<Rigidbody>() : null;
        private float PlayerDistance() => director != null && director.Vehicle != null ? FlatDistance(director.Vehicle.transform.position, transform.position) : float.PositiveInfinity;
        // Push harder while the player is close and both kombis want the same queue (traffic rules and passing checks still apply).
        private float RaceBoost() => target != null && !target.Terminal && director != null && target == director.PlayerTargetStation && PlayerDistance() < 120f ? profile.raceBoost : 1f;
        private void FollowRoute()
        {
            if(cityNavigation!=null && target!=null)
            {
                routeIndex=NearestRouteIndex(transform.position);
                Vector3 point=cityNavigation.Point(target.ServicePoint);
                // Never sit still for lack of a plan: follow the trip road until a route is found.
                if(!cityNavigation.HasPath){if(Time.time>=nextNoPathLog){nextNoPathLog=Time.time+5f;Say("No direct route to "+target.name+": following the trip road");}point=LanePoint(Mathf.Clamp(NearestRouteIndex(transform.position+transform.forward*15f),0,route.Length-1));}
                // Ruthless crews cruise at about 100 km/h wherever the road is straight (Drive slows for bends),
                // but brake in time to stop in the bay of the stop they are going for.
                float cruise=profile.ignoresRules?Mathf.Max(27.8f,speed*profile.speedMultiplier*RaceBoost()):speed*profile.speedMultiplier*RaceBoost();
                float toStop=FlatDistance(target.ServicePoint.position,transform.position);
                cruise=Mathf.Min(cruise,Mathf.Sqrt(2f*profile.braking*.5f*Mathf.Max(0f,toStop-2f))+1.5f);
                Drive(point,cruise);
                return;
            }
            if (FlatDistance(route[routeIndex].position, transform.position) < 5f)
            {
                if (routeIndex == route.Length - 1) direction = -1;
                if (routeIndex == 0) direction = 1;
                routeIndex = Mathf.Clamp(routeIndex + direction, 0, route.Length - 1);
            }
            Drive(LanePoint(routeIndex), speed * profile.speedMultiplier * RaceBoost());
        }
        public static Vector3 LeftOffset(Vector3 forward, float width) => -Vector3.Cross(Vector3.up, forward.normalized) * width;
        private Vector3 LanePoint(int index)
        {
            int previous = Mathf.Clamp(index - direction, 0, route.Length - 1);
            int next = Mathf.Clamp(index + direction, 0, route.Length - 1);
            Vector3 forward = route[next].position - route[previous].position; forward.y = 0f;
            return route[index].position + LeftOffset(forward, laneWidth * .5f);
        }
        private float RouteDistance(int index)
        {
            if ((index - routeIndex) * direction < 0) return float.PositiveInfinity;
            float distance = FlatDistance(transform.position, route[routeIndex].position);
            for (int i = routeIndex; i != index; i += direction) distance += FlatDistance(route[i].position, route[i + direction].position);
            return distance;
        }
        // A stop just ahead (up to 80 m, same direction) with people waiting and free seats is always taken:
        // a kombi crew never drives past a full queue to chase a stop further on.
        private PassengerStation QueueJustAhead()
        {
            if (Onboard >= cabin.Seats.Length) return null;
            PassengerStation best = null; float nearest = float.MaxValue;
            foreach (var s in stations)
            {
                if (s == null || s.Terminal || !s.HasWaiting) continue;
                float along = s.Along(transform), lateral = Mathf.Abs(Vector3.Dot(transform.position - s.ServicePoint.position, s.ServicePoint.right));
                Vector3 f = s.ServicePoint.forward; f.y = 0f;
                if (along < -80f || along > 3f || lateral > 8f || Vector3.Dot(transform.forward, f.normalized) < .5f) continue;
                if (-along < nearest) { nearest = -along; best = s; }
            }
            return best;
        }
        private void ChooseTarget()
        {
            var queue = QueueJustAhead();
            if (queue != null)
            {
                if (queue != target) Say("Pulling in at " + queue.name + " (waiting " + queue.WaitingCount + ")");
                target = queue; destinationIndex = NearestRouteIndex(queue.ServicePoint.position); nextEvaluation = Time.time + profile.reassessSeconds; return;
            }
            // A rider whose stop is now behind the kombi gets off at the next stop ahead instead.
            var behind = new List<StationPassenger>();
            foreach (var r in riders) if (r.Key != null && r.Value != null && !r.Value.Terminal && r.Value != target && float.IsPositiveInfinity(RouteDistance(NearestRouteIndex(r.Value.ServicePoint.position)))) behind.Add(r.Key);
            foreach (var person in behind) riders[person] = NextStopAhead();
            nextEvaluation = Time.time + profile.reassessSeconds;
            PassengerStation best = null; float bestValue = float.NegativeInfinity, currentValue = float.NegativeInfinity; int bestIndex = routeIndex;
            var playerTarget = director != null ? director.PlayerTargetStation : null;
            foreach (var station in stations)
            {
                if (station == null || station.Terminal || direction < 0) continue;
                int drops = Drops(station);
                bool canBoard = station.HasWaiting && Onboard < cabin.Seats.Length;
                if (!canBoard && drops == 0) continue;
                int index = NearestRouteIndex(station.ServicePoint.position);
                int count = Physics.OverlapSphereNonAlloc(station.ServicePoint.position, 10f, congestion, ~0, QueryTriggerInteraction.Ignore);
                int vehicles = 0;
                for (int i = 0; i < count; i++) if (congestion[i].attachedRigidbody != null && congestion[i].attachedRigidbody != body && congestion[i].attachedRigidbody != PlayerBody) vehicles++;
                float routeDistance = RouteDistance(index);
                if (float.IsPositiveInfinity(routeDistance) && cityNavigation != null) routeDistance = FlatDistance(station.ServicePoint.position, transform.position) * 2f;   // round the block
                float utility = profile.Utility(canBoard ? station.WaitingCount : 0, cabin.Seats.Length - Onboard, routeDistance, speed, vehicles, false) + drops * profile.passengerValue;
                // Like real kombi crews, go for the queue the player is about to load from.
                if (canBoard && station == playerTarget) utility += profile.contestBonus;
                if (station == target) currentValue = utility;
                if (utility > bestValue) { best = station; bestValue = utility; bestIndex = index; }
            }
            if (target != null && (target.HasWaiting || Drops(target) > 0) && best != target && bestValue < currentValue + profile.switchAdvantage) return;
            if (best != target && best != null)
                Say(best == playerTarget && profile.contestBonus > 0f && PlayerDistance() < 250f ? "Racing you to " + best.name + "!" : "Targeting " + best.name + " (waiting " + best.WaitingCount + ", dropping " + Drops(best) + ")");
            target = best; destinationIndex = bestIndex;
        }
        private IEnumerator Collect()
        {
            var stop = target;
            // Riders whose stop this is get off first, walking out through the door.
            var leaving = new List<StationPassenger>();
            foreach (var r in riders) if (r.Key != null && r.Value == stop) leaving.Add(r.Key);
            for (int i = 0; i < leaving.Count; i++)
            {
                riders.Remove(leaving[i]);
                var arrival = stop.ClaimArrival(leaving[i], out bool seated);
                leaving[i].LeaveAt(arrival != null ? arrival : stop.transform, seated, cabin.Doorway, i * .55f);
            }
            if (leaving.Count > 0)
            {
                Say("Dropping off " + leaving.Count + " at " + stop.name);
                float until = Time.time + 3f + leaving.Count * .6f;
                while (Time.time < until && leaving.Exists(x => x != null && x.State != PassengerState.Delivered)) { Brake(); yield return null; }
            }
            if (stop.HasWaiting && Onboard < cabin.Seats.Length)
                yield return stop.Board(transform, cabin.Doorway, cabin.Seats, Onboard,
                    person => { PassengersTaken++; riders[person] = PickDestination(stop); Say("Picked up passenger for " + (riders[person] != null ? riders[person].name : "the terminal") + " - " + Onboard + " on board"); },
                    () => !shiftEnded && isActiveAndEnabled && stop != null && stop.CanLoadFrom(transform) && body.linearVelocity.magnitude < .6f);
            stop.Release(transform); target = null; State = RivalState.Depart; nextDeparture = Time.time + 2f;
            Say("Departing " + stop.name); routeIndex = NearestRouteIndex(transform.position);
        }
        // A vehicle standing at a bus stop (a loading rival, the player or a stopped car) may be overtaken.
        private bool ServiceStopAhead(RaycastHit hit)
        {
            var other = hit.rigidbody;
            if (other == null || other.linearVelocity.magnitude > 1f) return false;
            // Not past the stop this kombi wants to load at: queue behind (or pull alongside) instead.
            if (target != null && !target.Terminal && target.HasWaiting && Onboard < cabin.Seats.Length && FlatDistance(target.ServicePoint.position, other.position) < 20f) return false;
            var rival = other.GetComponentInParent<RivalKombiAI>();
            if (rival != null && (rival.State == RivalState.Boarding || rival.FinishedTrip)) return true;
            foreach (var station in stations)
                if (station != null && FlatDistance(station.ServicePoint.position, other.position) < 15f) return true;
            return false;
        }
        private bool Clear(Vector3 origin, Vector3 forward, float distance, out RaycastHit nearest)
        {
            int count = Physics.SphereCastNonAlloc(origin, 1f, forward, obstacles, distance, ~0, QueryTriggerInteraction.Ignore);
            var hits = count == obstacles.Length ? Physics.SphereCastAll(origin, 1f, forward, distance, ~0, QueryTriggerInteraction.Ignore) : obstacles;
            if (hits != obstacles) count = hits.Length;
            nearest = default; float best = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var hit = hits[i]; if (hit.transform.IsChildOf(transform) || hit.normal.y > .6f) continue;
                // Small static props (signal poles, sign posts, kerb furniture) beside the lane are not traffic ahead.
                if (hit.rigidbody == null && hit.collider.bounds.extents.magnitude < 3f) continue;
                if (hit.distance < best) { best = hit.distance; nearest = hit; }
            }
            return best == float.MaxValue;
        }
        private void Drive(Vector3 point, float desiredSpeed)
        {
            var road=cityNavigation!=null?cityNavigation.Node:null;
            passOffset=Mathf.MoveTowards(passOffset,passing?3.1f:0f,Time.fixedDeltaTime*1.2f);
            point+=transform.right*passOffset;
            var condition=GetComponent<KombiShift2.Vehicle.KombiVehicleCondition>();
            if(condition!=null)desiredSpeed*=condition.PowerFactor;
            point += SideClearance(ref desiredSpeed);
            Vector3 delta = point - transform.position; delta.y = 0f;
            float steering = Vector3.SignedAngle(transform.forward, delta, Vector3.up);
            desiredSpeed *= Mathf.Lerp(1f, .25f, Mathf.InverseLerp(10f, 65f, Mathf.Abs(steering)));
            Vector3 origin = transform.position + Vector3.up;
            float actualSpeed = body.linearVelocity.magnitude;
            float braking = Mathf.Max(.5f, profile.braking);
            float detectionDistance = Mathf.Max(14f, Mathf.Max(actualSpeed * profile.followingSeconds + 8f, actualSpeed * actualSpeed / (2f * braking) + 8f));
            bool clear = Clear(origin, transform.forward, detectionDistance, out var obstacle);
            blockedTime = clear ? 0f : blockedTime + Time.fixedDeltaTime;
            Blocker = clear ? "" : $"{obstacle.collider.name}{(obstacle.rigidbody != null ? " (vehicle)" : "")} {obstacle.distance:0.0} m";
            // Passing is restricted to a second same-direction lane in the baked road metadata.
            var junction=CityIntersection.Near(point);
            if(road!=null)
            {
                // Ruthless crews ignore the posted limit; only physics (about 80 km/h) holds them back.
                desiredSpeed=Mathf.Min(desiredSpeed,profile.ignoresRules?28f:road.speedLimit/3.6f*profile.LimitTolerance);
                // Overtake a kombi loading at a stop, or (aggressive kombis) a queue that has stood still for 4 s.
                bool stoppedAtStop=!clear&&(ServiceStopAhead(obstacle)||(profile.personality==RivalPersonality.Aggressive&&obstacle.rigidbody!=null&&obstacle.rigidbody.linearVelocity.magnitude<1f&&blockedTime>4f));
                bool slowAhead=!clear&&obstacle.rigidbody!=null&&Vector3.Dot(obstacle.rigidbody.linearVelocity,transform.forward)<desiredSpeed*.8f;
                // Within 35 m of the stop it wants to load at, a rival never overtakes into a spot past the stop.
                bool nearOwnStop=target!=null&&!target.Terminal&&target.HasWaiting&&Onboard<cabin.Seats.Length&&target.Along(transform)>-35f&&target.Along(transform)<3f;
                if(nearOwnStop)slowAhead=false;
                // Ruthless crews also pass near junctions and from a queued stop (obstacle about 4 m ahead of the centre).
                if(!passing && !nearOwnStop && profile.allowOvertaking && (road.allowPassing && road.width>=13f || stoppedAtStop || profile.ignoresRules&&(slowAhead||stoppedAtStop)) && (junction==null||profile.ignoresRules) && !clear && obstacle.rigidbody!=null && obstacle.distance>2.8f && blockedTime>(stoppedAtStop||profile.ignoresRules?.5f:2f) && Mathf.Abs(steering)<12f && Time.time>nextPass)
                {
                    Vector3 lane=origin+transform.right*3.1f;
                    // The passing lane must be road all the way: never overtake over a kerb or verge.
                    bool asphalt=CityRoadGeometry.OnRoad(lane+transform.forward*6f)&&CityRoadGeometry.OnRoad(lane+transform.forward*16f)&&CityRoadGeometry.OnRoad(lane+transform.forward*28f);
                    if(asphalt&&Clear(lane,transform.forward,stoppedAtStop?35f:profile.ignoresRules?60f:45f,out _) && Clear(lane,-transform.forward,stoppedAtStop?12f:20f,out _)){passing=true;servicePass=stoppedAtStop;passUntil=Time.time+(stoppedAtStop?5f:7f);Say(stoppedAtStop?"Overtaking a kombi loading at the stop":"Passing slow traffic in a clear same-direction lane");}
                }
                if(passing && (Time.time>passUntil||(!road.allowPassing&&!servicePass&&!profile.ignoresRules)||junction!=null))
                {
                    Vector3 lane=origin-transform.right*3.1f;
                    if(Clear(lane,transform.forward,12f,out _)&&Clear(lane,-transform.forward,12f,out _)){passing=false;servicePass=false;nextPass=Time.time+3;}
                }
            }
            // Stuck recovery: a rival that has not moved for a while (and is not simply waiting out a red
            // light) squeezes through slowly, the way a kombi driver would, instead of freezing forever.
            bool redLight = junction != null && junction.signalised && !junction.SignalAllows(transform.forward) && !profile.ignoresRules;
            waitingAtRed = redLight;
            queued = !clear && obstacle.rigidbody != null;
            // Aggressive kombis lose patience at a red light after 10 s and edge through; others wait out the cycle.
            float stuckLimit = redLight ? (profile.personality == RivalPersonality.Aggressive ? 10f : (CityIntersection.GreenSeconds + CityIntersection.AmberSeconds + CityIntersection.AllRedSeconds) * junction.PhaseCount + 5f) : 3f;
            if ((transform.position - progressAnchor).sqrMagnitude > 4f) { progressAnchor = transform.position; progressAt = Time.time; }
            if (Time.time - progressAt > stuckLimit && Time.time >= forceUntil)
            { forceUntil = Time.time + 4f; progressAt = Time.time; Say("Squeezing through the hold-up"); }
            bool forcing = Time.time < forceUntil;
            if (forcing) desiredSpeed = Mathf.Min(desiredSpeed, 7f);
            // Squeezing through never rams a vehicle close ahead.
            if (!clear && (!forcing || (obstacle.rigidbody != null && obstacle.distance < 6f)))
            {
                float leadSpeed=obstacle.rigidbody!=null?Mathf.Max(0f,Vector3.Dot(obstacle.rigidbody.linearVelocity,transform.forward)):0f;
                float safeDistance=Mathf.Max(0f,obstacle.distance-4f);
                float safeSpeed=Mathf.Sqrt(leadSpeed*leadSpeed+2f*braking*safeDistance);
                desiredSpeed=Mathf.Min(desiredSpeed,safeSpeed);
            }
            if(junction!=cityStop){cityStop=junction;cityStopCompleted=false;cityStoppedAt=0;junctionWaitStart=0f;}
            if(junction!=null && !forcing && !profile.ignoresRules)
            {
                bool occasionalRollingStop=profile.personality==RivalPersonality.Aggressive&&Mathf.RoundToInt(Mathf.Abs(junction.transform.position.x+junction.transform.position.z))%7==0;
                bool stopRequired=junction.RequiresStop(transform.forward)&&!occasionalRollingStop;
                if(stopRequired&&!cityStopCompleted)
                {
                    if(actualSpeed<.3f){if(cityStoppedAt==0)cityStoppedAt=Time.time;cityStopCompleted=Time.time-cityStoppedAt>.4f;}
                }
                bool mayEnter=junction.MayEnter(body,transform.forward,point+transform.forward*12f);
                // Aggressive kombis do not wait for a fully empty junction on green: after 2 s they push in.
                if(!mayEnter&&profile.personality==RivalPersonality.Aggressive&&junction.SignalAllows(transform.forward))
                {if(junctionWaitStart==0f)junctionWaitStart=Time.time;mayEnter=Time.time-junctionWaitStart>2f;}
                else if(mayEnter)junctionWaitStart=0f;
                // Hold at the painted stop line, not wherever the look-ahead point first touched the junction.
                if(stopRequired&&!cityStopCompleted || !mayEnter)
                {
                    Vector3 toJunction=junction.transform.position-transform.position;toJunction.y=0f;
                    float toLine=toJunction.magnitude-(junction.StopLineDistance(transform.forward)+2.2f);
                    desiredSpeed=Vector3.Dot(toJunction,transform.forward)>0f&&toLine>.5f?Mathf.Min(desiredSpeed,Mathf.Sqrt(2f*braking*.6f*toLine),6f):0f;
                    if(stopRequired&&!cityStopCompleted&&toLine>.5f)cityStoppedAt=0f;
                }
            }
            if (!headingHome && blockedTime > 25f && Time.time >= nextEvaluation)
            { target = null; ChooseTarget(); Say("Blocked route: reassessing demand; waiting for clearance"); }
            foreach (var zone in KombiRoadRules.Active)
            {
                float distance = Vector3.Distance(zone.transform.position, transform.position);
                if (distance > 25f) continue;
                if (!profile.ignoresRules && (zone.rule == RoadRule.SpeedLimit || zone.rule == RoadRule.Crossing || zone.rule == RoadRule.Hump)) desiredSpeed = Mathf.Min(desiredSpeed, zone.limit / 3.6f * profile.LimitTolerance);
                if (zone.rule == RoadRule.NoEntry)
                {
                    Vector3 toZone = zone.transform.position - transform.position;
                    float ahead = Vector3.Dot(transform.forward, toZone);
                    float lateral = Mathf.Abs(Vector3.Dot(transform.right, toZone));
                    float halfWidth = zone.TryGetComponent<BoxCollider>(out var zoneCollider) ? zoneCollider.size.x * .5f : 0f;
                    if (ahead > 0f && ahead < 14f && lateral <= laneWidth * .5f + halfWidth) desiredSpeed = 0f;
                }
            }
            // Flat out is only for straights: brake down to ~50 km/h for the next junction, where the turn is.
            if (profile.ignoresRules && desiredSpeed > 14f)
                foreach (var j in CityIntersection.Active)
                {
                    if (j == null) continue;
                    Vector3 to = j.transform.position - transform.position; to.y = 0f;
                    float ahead = Vector3.Dot(to, transform.forward), gap = to.magnitude - j.radius;
                    if (ahead <= 0f || gap > 90f) continue;
                    desiredSpeed = Mathf.Min(desiredSpeed, Mathf.Sqrt(14f * 14f + 2f * braking * .7f * Mathf.Max(0f, gap)));
                }
            // Wedged on a corner or kerb with nothing ahead: back up 1.4 s with the wheel turned the other way,
            // then drive on, like a driver making a three-point turn.
            if (Time.time >= reverseUntil && desiredSpeed > 1f && clear && actualSpeed < .4f && Time.time - lastMovedAt > 2.5f && Time.time >= nextReverse)
            { reverseUntil = Time.time + 1.4f; nextReverse = Time.time + 5f; reverseSteer = -Mathf.Sign(steering) * profile.maxSteering; Say("Backing up to make the turn"); }
            if (Time.time < reverseUntil)
            {
                for (int i = 0; i < wheels.Length; i++)
                { wheels[i].steerAngle = i < 2 ? reverseSteer : 0f; wheels[i].brakeTorque = 0f; wheels[i].motorTorque = -profile.acceleration * .7f * body.mass * wheels[i].radius / 4f; }
                return;
            }
            float error = desiredSpeed - actualSpeed;
            for (int i = 0; i < wheels.Length; i++)
            {
                wheels[i].steerAngle = i < 2 ? Mathf.Clamp(steering, -profile.maxSteering, profile.maxSteering) : 0f;
                wheels[i].motorTorque = desiredSpeed > .1f && error > 0f ? Mathf.Min(error, profile.acceleration) * body.mass * wheels[i].radius / 4f : 0f;
                wheels[i].brakeTorque = desiredSpeed < .1f || error < -.3f ? profile.braking * body.mass * wheels[i].radius / 4f : 0f;
            }
        }
        // Vehicles alongside (within 2.9 m sideways and 5 m along): steer away from them instead of into
        // them, and ease off when it is the player, so kombis racing side by side never rub and stick.
        private Vector3 SideClearance(ref float desiredSpeed)
        {
            Vector3 push = Vector3.zero;
            int count = Physics.OverlapSphereNonAlloc(transform.position, 6f, beside, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var other = beside[i].attachedRigidbody;
                if (other == null || other == body || other.transform.IsChildOf(transform)) continue;
                Vector3 local = transform.InverseTransformPoint(other.worldCenterOfMass);
                if (Mathf.Abs(local.z) > 5f || Mathf.Abs(local.x) > 2.9f || Mathf.Abs(local.x) < .2f) continue;
                float overlap = 2.9f - Mathf.Abs(local.x);
                push -= transform.right * Mathf.Sign(local.x) * overlap * 2.5f;
                if (other == PlayerBody && local.z > -1f) desiredSpeed = Mathf.Min(desiredSpeed, Mathf.Max(3f, other.linearVelocity.magnitude - 1f));
            }
            return Vector3.ClampMagnitude(push, 5f);
        }
        private void Brake() { progressAt = Time.time; lastMovedAt = Time.time; if (wheels == null) return; foreach (var wheel in wheels) { wheel.motorTorque = 0f; wheel.brakeTorque = 4000f; } }
        private void OnDisable() { if (target != null) target.Release(transform); Brake(); }
        private int NearestRouteIndex(Vector3 point)
        {
            int nearest = 0; float best = float.MaxValue;
            if (route == null) return 0;
            for (int i = 0; i < route.Length; i++) { float d = FlatDistance(point, route[i].position); if (d < best) { best = d; nearest = i; } }
            return nearest;
        }
        private static float FlatDistance(Vector3 a, Vector3 b) { a.y = b.y; return Vector3.Distance(a, b); }
    }
}
