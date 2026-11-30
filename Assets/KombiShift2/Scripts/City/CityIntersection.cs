using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace KombiShift2.City
{
    [Serializable] public sealed class CityIntersectionArm
    {
        public string id,control; public float bearing,width; public bool major,incoming,outgoing; public int phase;
        public Vector3 approachPoint;
        public Renderer lampHead,repeater;
        // Measured at runtime from the asphalt (CityRoadGeometry): where the arm meets the junction
        // (mouth), where the stop line is painted and traffic stops, and the kerbs at the stop line.
        [NonSerialized] public float mouth=-1f,stopLine=-1f,leftKerb,rightKerb,centreShift;
        public Vector3 Direction=>new(Mathf.Sin(bearing*Mathf.Deg2Rad),0f,Mathf.Cos(bearing*Mathf.Deg2Rad));
    }
    public sealed class CityIntersection : MonoBehaviour
    {
        public static readonly List<CityIntersection> Active=new();
        public string junctionId,junctionType,control; public int[] nodeIds=Array.Empty<int>(); public bool signalised,stopControlled,roundabout; public float radius=8f;
        public CityIntersectionArm[] arms=Array.Empty<CityIntersectionArm>();
        [HideInInspector] public Renderer[] eastWestLamps,northSouthLamps;
        readonly List<Reservation> reservations=new(); readonly Dictionary<Rigidbody,float> waiting=new(); readonly Collider[] occupants=new Collider[24]; MaterialPropertyBlock lamp;
        public const float GreenSeconds=10f,AmberSeconds=3f,AllRedSeconds=2f,PlatoonGap=8f;
        struct Reservation { public Rigidbody vehicle; public Vector3 heading,exitDirection; public bool entered; public float reservedAt; }
        void Awake()
        {
            lamp=new MaterialPropertyBlock();
            // A "junction" with fewer than three roads is a bend or a point on a straight road: signals
            // there stood in the middle of the road. It becomes an ordinary uncontrolled stretch.
            int roads=arms==null?0:arms.Count(a=>a!=null);
            if(signalised&&roads<3)
            {
                signalised=false;control="None";
                foreach(var arm in arms)if(arm!=null&&arm.control=="Signal")arm.control="None";
            }
            AssignPhases();
        }
        // Signal convention: approaches that cross each other never share a green. Only opposing or
        // parallel approaches (within 30 degrees of straight on) run together; the main road keeps phase 0.
        // The saved data put every "major" arm in one phase, which gave crossing greens at skewed junctions.
        void AssignPhases()
        {
            if(!signalised||arms==null)return;
            var phases=new List<List<float>>();
            foreach(var arm in arms.Where(a=>a!=null&&a.incoming).OrderByDescending(a=>a.major))
            {
                int p=0;for(;p<phases.Count;p++)if(phases[p].All(b=>{float d=Mathf.Abs(Mathf.DeltaAngle(b,arm.bearing));return d>=150f||d<=30f;}))break;
                if(p==phases.Count)phases.Add(new List<float>());
                phases[p].Add(arm.bearing);arm.phase=p;
            }
        }
        // Three-aspect signal heads replace the placeholder sphere lamps at runtime (scene unchanged).
        CitySignalHead[] heads=Array.Empty<CitySignalHead>(),repeaters=Array.Empty<CitySignalHead>(),secondaries=Array.Empty<CitySignalHead>();
        bool measured;
        public const float ZebraLength=3f;
        // The stop line, in metres from the junction centre, for traffic arriving with [heading].
        public float StopLineDistance(Vector3 heading){MeasureArms();int index=ArmIndex(heading);return index>=0&&arms[index].stopLine>0f?arms[index].stopLine:radius;}
        // Finds each arm's mouth: the point nearest the junction where the road is still its normal width
        // (beyond it the kerbs flare into the junction). Stop lines sit just outside the mouth; at signals
        // a 3 m zebra crossing goes between the mouth and the stop line.
        public void MeasureArms()
        {
            if(measured||arms==null)return;measured=true;
            Vector3 centre=transform.position;
            foreach(var arm in arms)
            {
                if(arm==null)continue;
                Vector3 outward=arm.Direction,travel=-outward,right=Vector3.Cross(Vector3.up,travel);
                float y=arm.approachPoint!=Vector3.zero?arm.approachPoint.y:centre.y;
                Vector3 At(float d){var p=centre+outward*d;p.y=y;return p;}
                var widths=new List<float>();
                for(float d=radius+8f;d<=radius+20f;d+=2f)if(CityRoadGeometry.Across(At(d),travel,out float l,out float r))widths.Add(l+r);
                float fallback=Mathf.Max(radius,3f);
                if(widths.Count<3){arm.mouth=fallback;}
                else
                {
                    widths.Sort();float normal=widths[widths.Count/2];float m=radius+8f;
                    for(float d=radius+8f;d>=radius*.4f;d-=.5f)
                    {if(!CityRoadGeometry.Across(At(d),travel,out float l,out float r)||l+r>normal+1f)break;m=d;}
                    arm.mouth=Mathf.Clamp(m,radius*.5f,radius+10f);
                }
                arm.stopLine=arm.mouth+1f;   // 1 m back from the junction edge (no zebra crossing in front of it)
                if(CityRoadGeometry.Across(At(arm.stopLine),travel,out float left,out float rightKerb))
                {arm.leftKerb=left;arm.rightKerb=rightKerb;arm.centreShift=(rightKerb-left)*.5f;}
                else{arm.leftKerb=arm.rightKerb=Mathf.Max(2.5f,arm.width*.5f);arm.centreShift=0f;}
            }
        }
        // A point on the road on this arm's centre line, [distance] metres from the junction centre.
        public Vector3 ArmPoint(CityIntersectionArm arm,float distance)
        {
            Vector3 p=transform.position+arm.Direction*distance+Vector3.Cross(Vector3.up,-arm.Direction)*arm.centreShift;
            p.y=arm.approachPoint!=Vector3.zero?arm.approachPoint.y:transform.position.y;return p;
        }
        // The marking builder normally builds every junction's signals first (using cached measurements);
        // this is the fallback for scenes without it.
        System.Collections.IEnumerator Start(){yield return null;BuildSignals();}
        // Cached measurements: mouth, stop line, left kerb, right kerb, centre shift per arm.
        public string CacheKey=>(string.IsNullOrEmpty(junctionId)?name:junctionId)+"@"+Mathf.RoundToInt(transform.position.x)+","+Mathf.RoundToInt(transform.position.z);
        public float[] Measurements(){MeasureArms();var v=new float[(arms?.Length??0)*5];for(int i=0;i<v.Length/5;i++){var a=arms[i];if(a==null)continue;v[i*5]=a.mouth;v[i*5+1]=a.stopLine;v[i*5+2]=a.leftKerb;v[i*5+3]=a.rightKerb;v[i*5+4]=a.centreShift;}return v;}
        public bool ApplyMeasurements(float[] v)
        {
            if(measured||arms==null||v==null||v.Length!=arms.Length*5)return false;
            for(int i=0;i<arms.Length;i++){var a=arms[i];if(a==null)continue;a.mouth=v[i*5];a.stopLine=v[i*5+1];a.leftKerb=v[i*5+2];a.rightKerb=v[i*5+3];a.centreShift=v[i*5+4];}
            measured=true;return true;
        }
        bool signalsBuilt;
        // Places the signals (or turns the junction into give-way). Runs once; the marking builder calls
        // it first so stop lines and zebras match the final control of every arm.
        public void BuildSignals()
        {
            if(signalsBuilt)return;signalsBuilt=true;
            if(arms==null||!signalised)return;
            MeasureArms();
            heads=new CitySignalHead[arms.Length];repeaters=new CitySignalHead[arms.Length];secondaries=new CitySignalHead[arms.Length];
            var used=new List<Vector3>();
            for(int i=0;i<arms.Length;i++)
            {
                var arm=arms[i];if(arm==null)continue;
                // The saved placeholder lamps and posts were placed from the rough road graph: hide them
                // (and their colliders, which could stand in the carriageway) and place real signals.
                HidePlaceholder(arm.lampHead);HidePlaceholder(arm.repeater);
                if(!arm.incoming)continue;
                Vector3 travel=-arm.Direction,left=-Vector3.Cross(Vector3.up,travel);
                // Primary: near side, on the driver's left, level with the stop line, facing the traffic.
                Vector3 stop=ArmPoint(arm,arm.stopLine);
                if(Kerbside(stop,left,arm.leftKerb,travel,used,out var ground)||Kerbside(stop,-left,arm.rightKerb,travel,used,out ground)){heads[i]=CitySignalHead.Create(transform,ground,arm.Direction);used.Add(ground);}
            }
            // Never an invisible signal: if any approach has no pole on the pavement, the junction is
            // run as give-way instead.
            if(arms.Where((a,k)=>a!=null&&a.incoming&&heads[k]==null).Any())
            {
                foreach(var head in heads)if(head!=null)Destroy(head.gameObject);
                heads=new CitySignalHead[arms.Length];
                signalised=false;control="GiveWay";
                foreach(var arm in arms)if(arm!=null&&arm.control=="Signal")arm.control="GiveWay";
                return;
            }
            // Secondary: across the junction on the driver's right, beyond the far crossing, facing the approach.
            for(int i=0;i<arms.Length;i++)
            {
                var arm=arms[i];if(arm==null||!arm.incoming||heads[i]==null)continue;
                Vector3 travel=-arm.Direction,right=Vector3.Cross(Vector3.up,travel);
                var exit=arms.Where(a=>a!=null&&a!=arm).OrderBy(a=>Vector3.Angle(a.Direction,travel)).FirstOrDefault();
                if(exit==null||Vector3.Angle(exit.Direction,travel)>35f)continue;
                Vector3 far=ArmPoint(exit,exit.mouth+1f);
                if(!CityRoadGeometry.Across(far,travel,out _,out float kerb))kerb=Mathf.Max(2.5f,exit.width*.5f);
                if(Kerbside(far,right,kerb,travel,used,out var ground)){secondaries[i]=CitySignalHead.Create(transform,ground,arm.Direction);used.Add(ground);}
            }
        }
        void HidePlaceholder(Renderer placeholder)
        {
            if(placeholder==null)return;placeholder.enabled=false;
            foreach(var c in placeholder.GetComponents<Collider>())c.enabled=false;
            Vector3 ground=placeholder.transform.position-Vector3.up*3f;
            foreach(Transform child in transform)
            {
                if(child.name!="Traffic signal post")continue;
                Vector3 d=child.position-ground;d.y=0f;
                if(d.sqrMagnitude<.3f*.3f){if(child.TryGetComponent<Renderer>(out var old))old.enabled=false;foreach(var c in child.GetComponents<Collider>())c.enabled=false;}
            }
        }
        // Just beyond the kerb on [side] of [at], on clear pavement: 0.6-2.5 m behind the kerb line,
        // up to 1.5 m before/after the given point along the road.
        bool Kerbside(Vector3 at,Vector3 side,float kerb,Vector3 travel,List<Vector3> used,out Vector3 ground)
        {
            foreach(float along in new[]{0f,-.75f,.75f,-1.5f,1.5f})
                for(float back=.6f;back<=2.5f;back+=.3f)
                {
                    Vector3 candidate=at+side*(kerb+back)+travel*along;
                    if(!OffRoadGround(candidate,out var found))continue;
                    // Not on a traffic island or median: no asphalt just beyond the pole either.
                    if(CityRoadGeometry.OnRoad(candidate+side*1.5f)||CityRoadGeometry.OnRoad(candidate+side*3f))continue;
                    if(used.TrueForAll(u=>(u-found).sqrMagnitude>2.25f)){ground=found;return true;}
                }
            ground=default;return false;
        }
        bool OffRoadGround(Vector3 point,out Vector3 ground)
        {
            ground=default;
            if(!Physics.Raycast(new Vector3(point.x,transform.position.y+3f,point.z),Vector3.down,out var hit,6f,~0,QueryTriggerInteraction.Ignore))return false;
            if(hit.rigidbody!=null||hit.normal.y<.65f||Mathf.Abs(hit.point.y-transform.position.y)>1.2f)return false;
            if(hit.collider.GetComponent<CityRoadSurface>()!=null)return false;
            var renderer=hit.collider.GetComponent<Renderer>();
            if(renderer!=null)foreach(var m in renderer.sharedMaterials)if(m!=null&&(m.name.Contains("Asphalt")||m.name=="road"||m.shader.name.StartsWith("Kombi Shift/")))return false;
            // Clear of walls, trees and other street furniture up to head height.
            if(Physics.CheckCapsule(hit.point+Vector3.up*.6f,hit.point+Vector3.up*3.4f,.25f,~0,QueryTriggerInteraction.Ignore))return false;
            ground=hit.point;return true;
        }
        CitySignalHead.Aspect ArmAspect(CityIntersectionArm arm)=>!signalised||arm.phase!=Phase||AllRed?CitySignalHead.Aspect.Red:Amber?CitySignalHead.Aspect.Amber:CitySignalHead.Aspect.Green;
        public int PhaseCount { get { int count=0;if(arms!=null)foreach(var arm in arms)if(arm!=null&&arm.incoming)count=Mathf.Max(count,arm.phase+1);return Mathf.Max(1,count); } }
        float CycleTime { get { int hash=StableHash(string.IsNullOrEmpty(junctionId)?name:junctionId);float duration=GreenSeconds+AmberSeconds+AllRedSeconds;return Mathf.Repeat(Time.time+Mathf.Abs(hash%1000)*.031f,duration*PhaseCount); } }
        public int Phase=>Mathf.FloorToInt(CycleTime/(GreenSeconds+AmberSeconds+AllRedSeconds));
        float PhaseTime=>Mathf.Repeat(CycleTime,GreenSeconds+AmberSeconds+AllRedSeconds);
        public bool Amber=>PhaseTime>=GreenSeconds&&PhaseTime<GreenSeconds+AmberSeconds;
        public bool AllRed=>PhaseTime>=GreenSeconds+AmberSeconds;
        public bool MustStop(Vector3 heading)=>signalised&&!SignalAllows(heading);
        public bool RequiresStop(Vector3 heading){int index=ArmIndex(heading);return index>=0&&arms[index].control=="Stop";}
        void OnEnable(){if(!Active.Contains(this))Active.Add(this);} void OnDisable(){Active.Remove(this);}
        void Update()
        {
            if(lamp==null)lamp=new MaterialPropertyBlock();
            if(arms!=null)for(int i=0;i<arms.Length;i++){var arm=arms[i];if(arm==null)continue;var head=i<heads.Length?heads[i]:null;var repeater=i<repeaters.Length?repeaters[i]:null;
                var secondary=i<secondaries.Length?secondaries[i]:null;
                if(head!=null||repeater!=null){var aspect=ArmAspect(arm);if(head!=null)head.Show(aspect);if(repeater!=null)repeater.Show(aspect);if(secondary!=null)secondary.Show(aspect);}
                else{Color colour=ArmColour(arm);SetLamp(arm.lampHead,colour);SetLamp(arm.repeater,colour);}}
            reservations.RemoveAll(r=>r.vehicle==null||!r.vehicle.gameObject.activeInHierarchy||Vector3.Distance(r.vehicle.position,transform.position)>radius+(r.entered?6f:45f)||Time.time-r.reservedAt>(r.entered?15f:6f));
            var stale=new List<Rigidbody>();foreach(var pair in waiting)if(pair.Key==null||!pair.Key.gameObject.activeInHierarchy||Vector3.Distance(pair.Key.position,transform.position)>radius+45f)stale.Add(pair.Key);foreach(var vehicle in stale)waiting.Remove(vehicle);
        }
        Color ArmColour(CityIntersectionArm arm)=>!signalised||arm.phase!=Phase||AllRed?Color.red:Amber?new Color(1,.55f,.05f):Color.green;
        void SetLamp(Renderer renderer,Color color){if(renderer==null)return;lamp.SetColor("_Color",color);lamp.SetColor("_EmissionColor",color*2f);renderer.SetPropertyBlock(lamp);}
        public int ArmIndex(Vector3 heading)
        {
            heading.y=0f;if(heading.sqrMagnitude<.01f||arms==null)return -1;heading.Normalize();int best=-1;float dot=-2f;
            for(int i=0;i<arms.Length;i++){var arm=arms[i];if(arm==null||!arm.incoming)continue;float candidate=Vector3.Dot(heading,-arm.Direction);if(candidate>dot){dot=candidate;best=i;}}
            return best;
        }
        public bool SignalAllows(Vector3 heading){if(!signalised)return true;int index=ArmIndex(heading);return index>=0&&arms[index].phase==Phase&&!Amber&&!AllRed;}
        public bool MayEnter(Rigidbody vehicle,Vector3 heading,Vector3 exit)
        {
            if(vehicle==null)return false;heading.y=0f;heading.Normalize();Vector3 exitDirection=exit-transform.position;exitDirection.y=0f;exitDirection.Normalize();
            for(int i=0;i<reservations.Count;i++){var r=reservations[i];if(r.vehicle!=vehicle)continue;if(r.entered||!signalised)return true;if(!SignalAllows(heading)){reservations.RemoveAt(i);return false;}if(Vector3.Distance(vehicle.position,transform.position)<=radius){r.entered=true;r.reservedAt=Time.time;reservations[i]=r;}return true;}
            if(!SignalAllows(heading))return false;
            if(!waiting.ContainsKey(vehicle))waiting[vehicle]=Time.time;
            bool timeoutWinner=Time.time-waiting[vehicle]>6f&&waiting.Where(x=>x.Key!=null).OrderBy(x=>x.Value).ThenBy(x=>x.Key.name,StringComparer.Ordinal).First().Key==vehicle;
            if(timeoutWinner)
            {
                reservations.RemoveAll(r=>r.vehicle!=vehicle);
                waiting.Remove(vehicle);reservations.Add(new Reservation{vehicle=vehicle,heading=heading,exitDirection=exitDirection,entered=Vector3.Distance(vehicle.position,transform.position)<=radius,reservedAt=Time.time});return true;
            }
            foreach(var r in reservations)if(!SameMovement(r,heading,exitDirection)||Vector3.Distance(r.vehicle.position,vehicle.position)<PlatoonGap)return false;
            int count=Physics.OverlapSphereNonAlloc(transform.position,radius,occupants,~0,QueryTriggerInteraction.Ignore);
            for(int i=0;i<count;i++){var other=occupants[i].attachedRigidbody;if(other==null||other==vehicle||!IsRoadUser(other))continue;if(Vector3.Distance(other.position,transform.position)<radius*.7f){var r=reservations.Find(x=>x.vehicle==other);if(r.vehicle==null||!SameMovement(r,heading,exitDirection)||Vector3.Distance(other.position,vehicle.position)<PlatoonGap)return false;}var delta=other.position-vehicle.position;if(Vector3.Dot(delta,vehicle.transform.right)>1f&&other.linearVelocity.magnitude>1f&&delta.magnitude<radius*1.7f)return false;}
            int outside=Physics.OverlapSphereNonAlloc(exit,1.8f,occupants,~0,QueryTriggerInteraction.Ignore);
            for(int i=0;i<outside;i++){var other=occupants[i].attachedRigidbody;if(other==null||other==vehicle||!IsRoadUser(other))continue;var r=reservations.Find(x=>x.vehicle==other);if(r.vehicle==null||!SameMovement(r,heading,exitDirection)||Vector3.Distance(other.position,vehicle.position)<PlatoonGap)return false;}
            waiting.Remove(vehicle);reservations.Add(new Reservation{vehicle=vehicle,heading=heading,exitDirection=exitDirection,entered=Vector3.Distance(vehicle.position,transform.position)<=radius,reservedAt=Time.time});return true;
        }
        static bool SameMovement(Reservation r,Vector3 heading,Vector3 exitDirection)=>Vector3.Dot(r.heading,heading)>.95f&&Vector3.Dot(r.exitDirection,exitDirection)>.85f;
        static bool IsRoadUser(Rigidbody body)=>body.GetComponent<CityTrafficAgent>()!=null||body.GetComponentInParent<KombiShift2.Traffic.RivalKombiAI>()!=null||body.GetComponentInParent<KombiShift2.Traffic.KombiTrafficVehicle>()!=null||body.CompareTag("Player");
        static int StableHash(string value){unchecked{int hash=23;foreach(char c in value)hash=hash*31+c;return hash;}}
        public static CityIntersection Near(Vector3 point){CityIntersection best=null;float distance=float.MaxValue;foreach(var junction in Active){if(junction==null)continue;float d=Vector3.Distance(point,junction.transform.position);if(d<junction.radius+10f&&d<distance){distance=d;best=junction;}}return best;}
    }
}
