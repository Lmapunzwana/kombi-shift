using System.Linq;
using KombiShift2.Gameplay;
using UnityEngine;
namespace KombiShift2.UI
{
    public sealed class KombiDropoffMarker : MonoBehaviour
    {
        KombiShiftGameDirector director;LineRenderer ring;Material material;PassengerStation target;float next,completedUntil;string state;
        void Start()
        {
            director=GetComponent<KombiShiftGameDirector>();
            var go=new GameObject("Requested passenger stopping ring");go.transform.SetParent(transform,false);
            ring=go.AddComponent<LineRenderer>();ring.useWorldSpace=true;ring.loop=true;ring.positionCount=64;ring.widthMultiplier=.12f;
            material=new Material(Shader.Find("Sprites/Default"));ring.sharedMaterial=material;ring.enabled=false;
            director.TripChanged+=Changed;
        }
        void Changed(PassengerTrip trip){if(trip.state==TripState.Completed){completedUntil=Time.time+2f;state="COMPLETED";}}
        void Update()
        {
            if(director==null||director.Paused)return;
            if(Time.time>=next)
            {
                next=Time.time+.2f;
                var trip=director.Trips.Where(t=>t.requested&&t.state!=TripState.Completed).OrderBy(t=>(director.Stations[t.destination].ServicePoint.position-director.Vehicle.transform.position).sqrMagnitude).FirstOrDefault();
                if(trip!=null)
                {
                    target=director.Stations[trip.destination];float distance=Vector3.Distance(target.ServicePoint.position,director.Vehicle.transform.position);
                    bool aligned=target.MatchesApproach(director.Vehicle.transform);
                    state=trip.missed?"MISSED - STOP AT A SAFE RECOVERY STATION":distance<director.StoppingRadius&&aligned?(director.Vehicle.absoluteSpeed<2f?"READY":"STOPPING"):"APPROACHING";
                    ring.enabled=distance<300f;
                }
                else if(Time.time>completedUntil){target=null;ring.enabled=false;}
            }
            if(target==null||!ring.enabled)return;
            Color color=state=="READY"||state=="COMPLETED"?new Color(.2f,1f,.5f):state.StartsWith("MISSED")?new Color(1,.25f,.18f):new Color(1,.75f,.2f);
            color.a=.55f+Mathf.Sin(Time.time*3f)*.18f;ring.startColor=ring.endColor=color;
            // Outline the bay the kombi body must fit in: the service check allows the centre 1.2 m either side
            // and the stopping radius along the road; the box adds half a kombi (0.95 m wide, 2.4 m long).
            var service=target.ServicePoint;Vector3 forward=Vector3.ProjectOnPlane(service.forward,Vector3.up).normalized,right=Vector3.Cross(Vector3.up,forward);
            // The real loading bay: up to Lateral m either side of the loading line, from BayLength m behind the stop to 3 m past it.
            float halfWidth=PassengerStation.Lateral+.95f,halfLength=(PassengerStation.BayLength+3f)*.5f;Vector3 bayCentre=service.position+forward*((3f-PassengerStation.BayLength)*.5f);
            for(int i=0;i<64;i++)
            {
                float t=i/64f*4f;int side=Mathf.FloorToInt(t);float along=t-side;
                Vector2 a=side==0?new Vector2(-1,-1):side==1?new Vector2(1,-1):side==2?new Vector2(1,1):new Vector2(-1,1);
                Vector2 b=side==0?new Vector2(1,-1):side==1?new Vector2(1,1):side==2?new Vector2(-1,1):new Vector2(-1,-1);
                Vector2 c=Vector2.Lerp(a,b,along);
                ring.SetPosition(i,bayCentre+right*(c.x*halfWidth)+forward*(c.y*halfLength)+Vector3.up*.07f);
            }
        }
        void OnGUI()
        {
            if(target==null||ring==null||!ring.enabled||Camera.main==null||director==null||!director.RaceStarted||director.Paused||director.Finished)return;
            var p=Camera.main.WorldToScreenPoint(target.ServicePoint.position+Vector3.up*2.2f);
            // Only when the stop is actually on screen (never pinned to a screen edge over other HUD text).
            if(p.z<0||p.x<40||p.x>Screen.width-40||p.y<40||p.y>Screen.height-40)return;
            float distance=Vector3.Distance(target.ServicePoint.position,director.Vehicle.transform.position);
            Rect r=new(p.x-110,Screen.height-p.y-26,220,52);
            KombiUI.Fill(r,new Color(.02f,.035f,.04f,.8f));KombiUI.Fill(new Rect(r.x,r.y,3,r.height),state=="READY"?KombiUI.Win:KombiUI.Amber);
            KombiUI.Label(new Rect(r.x+12,r.y+3,r.width-16,24),target.name.ToUpperInvariant()+"   "+Mathf.RoundToInt(distance)+" m",KombiUI.Small,KombiUI.Chalk);
            KombiUI.Label(new Rect(r.x+12,r.y+25,r.width-16,24),state,KombiUI.Small,state=="READY"?KombiUI.Win:KombiUI.Amber);
        }
        void OnDestroy(){if(director!=null)director.TripChanged-=Changed;if(material!=null)Destroy(material);}
    }
}
