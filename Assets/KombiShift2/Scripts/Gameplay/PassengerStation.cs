using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace KombiShift2.Gameplay
{
    public sealed class PassengerStation : MonoBehaviour
    {
        [SerializeField] private StationPassenger[] people;
        [SerializeField] private Transform servicePoint;
        [SerializeField] private Transform[] arrivalSeats;
        [SerializeField] private bool terminal;
        // Several kombis may load from one queue at the same time (a rank has more than one bay);
        // each waiting person is claimed by exactly one kombi.
        private readonly HashSet<Transform> loading = new();
        private readonly HashSet<StationPassenger> claimed = new();
        public const float BayLength = 18f;
        // How far from the loading line a kombi may stand (a lane is about 3.5 m wide).
        public const float Lateral = 1.8f;
        private readonly Dictionary<Transform, StationPassenger> arriving = new();
        private int standingArrivals;
        public bool MatchesApproach(Transform vehicle)
        {
            Vector3 forward=ServicePoint.forward; forward.y=0f;
            Vector3 heading=vehicle.forward; heading.y=0f;
            float lateral=Vector3.Dot(vehicle.position-ServicePoint.position,ServicePoint.right);
            return Vector3.Dot(heading.normalized,forward.normalized)>.5f && Mathf.Abs(lateral)<Lateral;
        }
        // Distance of the vehicle along the stop's kerb line: 0 at the stop sign, negative behind it.
        public float Along(Transform vehicle) => Vector3.Dot(vehicle.position-ServicePoint.position,Vector3.ProjectOnPlane(ServicePoint.forward,Vector3.up).normalized);
        // In the loading bay: correct lane and heading, from 18 m behind the stop to 3 m past it,
        // so a kombi queued behind another one at the stop can still load.
        public bool InBay(Transform vehicle, float behind = BayLength)
        { float along=Along(vehicle); return MatchesApproach(vehicle) && along>-behind && along<3f; }
        // Double-parked beside a kombi that is loading here (one lane out, up to 8 m past the stop):
        // ranks load two abreast, so this kombi may load too.
        public bool DoubleParked(Transform vehicle)
        {
            if (loading.Count == 0 || loading.Contains(vehicle)) return false;
            Vector3 forward=ServicePoint.forward; forward.y=0f; Vector3 heading=vehicle.forward; heading.y=0f;
            float along=Along(vehicle), lateral=Vector3.Dot(vehicle.position-ServicePoint.position,ServicePoint.right);
            return Vector3.Dot(heading.normalized,forward.normalized)>.5f && lateral>-1f && lateral<4.8f && along>-BayLength && along<8f;
        }
        public bool CanLoadFrom(Transform vehicle) => InBay(vehicle) || DoubleParked(vehicle) || loading.Contains(vehicle);
        // Plain-language correction for the driver: wrong heading, or how far to move towards/away from the kerb.
        public string ApproachHint(Transform vehicle)
        {
            Vector3 forward=ServicePoint.forward; forward.y=0f;
            Vector3 heading=vehicle.forward; heading.y=0f;
            if(Vector3.Dot(heading.normalized,forward.normalized)<=.5f) return "Wrong direction for this stop: approach in the left lane facing the stop direction.";
            float lateral=Vector3.Dot(vehicle.position-ServicePoint.position,ServicePoint.right);
            if(Mathf.Abs(lateral)<Lateral) return "";
            float move=Mathf.Abs(lateral)-Lateral+.2f;
            return lateral>0f ? $"Pull {move:0.0} m further left, towards the kerb." : $"Move {move:0.0} m right, away from the kerb.";
        }
        public Transform ClaimArrival(StationPassenger person, out bool seated)
        {
            foreach(var seat in arrivalSeats ?? Array.Empty<Transform>())
            {
                if(seat==null || seat.childCount>0)continue;
                if(arriving.TryGetValue(seat,out var owner) && owner!=null && owner!=person)continue;
                if(people!=null && people.Any(x=>x!=null && !x.Collected && x.WaitingSeat==seat))continue;
                arriving[seat]=person; seated=true; return seat;
            }
            // Overflow passengers stand on the pavement. Never seat a person at an unsupported marker.
            var exit=new GameObject("Standing arrival "+standingArrivals).transform;
            exit.SetParent(ServicePoint.parent!=null?ServicePoint.parent:transform,true);
            exit.position=ServicePoint.position-ServicePoint.right*5f+ServicePoint.forward*(standingArrivals++*.8f+3f);
            exit.rotation=ServicePoint.rotation;
            var hits=Physics.RaycastAll(exit.position+Vector3.up*1.5f,Vector3.down,4f,~0,QueryTriggerInteraction.Ignore);
            float floor=float.NegativeInfinity;
            foreach(var hit in hits)
                if(hit.rigidbody==null && hit.normal.y>.7f && !hit.transform.IsChildOf(exit.parent) && hit.point.y>floor)floor=hit.point.y;
            if(!float.IsNegativeInfinity(floor))exit.position=new Vector3(exit.position.x,floor+.025f,exit.position.z);
            seated=false;return exit;
        }
        public bool Terminal => terminal;
        public Transform ServicePoint => servicePoint != null ? servicePoint : transform;
        public int WaitingCount => people == null ? 0 : people.Count(x => x != null && !x.Collected && !claimed.Contains(x));
        // People still at the stop, including any walking to a kombi but not yet aboard.
        public int StrandedCount => people == null ? 0 : people.Count(x => x != null && !x.Collected);
        // Every remaining person is already walking to a kombi that is loading here.
        public bool Reserved => loading.Count > 0 && WaitingCount == 0;
        public bool LoadingBy(Transform owner) => owner != null && loading.Contains(owner);
        public bool HasWaiting => !terminal && WaitingCount > 0;
        public StationPassenger[] People => people;
        public Transform[] ArrivalSeats => arrivalSeats;
        public void Configure(StationPassenger[] passengers, Transform point, Transform[] seats, bool isTerminal)
        { people = passengers; servicePoint = point; arrivalSeats = seats; terminal = isTerminal; }

        public bool TryReserve(Transform owner)
        {
            if (owner == null || !HasWaiting || !(InBay(owner) || DoubleParked(owner))) return false;
            loading.Add(owner); return true;
        }

        public IEnumerator Board(Transform owner, Transform door, Transform[] seats, int occupied, Action<StationPassenger> collected, Func<bool> mayContinue)
        {
            if (loading.Contains(owner) || !TryReserve(owner)) yield break;
            int moving = 0;
            occupied = 0;
            try
            {
                foreach (var person in people)
                {
                    if (!mayContinue()) break;
                    if (person == null || person.Collected || claimed.Contains(person)) continue;
                    while (occupied < seats.Length && seats[occupied].childCount > 0) occupied++;
                    if (occupied >= seats.Length) break;
                    Transform seat = seats[occupied++];
                    moving++; claimed.Add(person);
                    StartCoroutine(BoardTogether(person,door,seat,collected,mayContinue,()=>{moving--; if(!person.Boarded) claimed.Remove(person);}));
                }
                while (moving > 0) yield return null;
            }
            finally { loading.Remove(owner); }
        }

        private IEnumerator BoardTogether(StationPassenger person,Transform door,Transform seat,Action<StationPassenger> collected,Func<bool> mayContinue,Action completed)
        {
            try
            {
                yield return person.Board(door,seat,mayContinue);
                if (person.Boarded) collected?.Invoke(person);
            }
            finally { completed(); }
        }

        public void Release(Transform owner) { if (owner != null) loading.Remove(owner); }
    }
}
