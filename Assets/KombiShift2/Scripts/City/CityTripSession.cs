using System;
using System.Collections.Generic;
using System.Linq;
using KombiShift2.Gameplay;
using KombiShift2.Traffic;
using KombiShift2.UI;
using UnityEngine;
namespace KombiShift2.City
{
    [DefaultExecutionOrder(-500)]
    public sealed class CityTripSession : MonoBehaviour
    {
        public GameObject stationPrefab;
        public static bool Active {get;private set;}
        public static float SelectedDuration {get;private set;}
        // Everyone waiting at the pickup stops when the shift starts.
        public static int TotalDemand {get;private set;}
        // Metres from the start grid to the rank.
        public static float RunUp {get;private set;}
        void Awake()
        {
            Active=false;SelectedDuration=0;TotalDemand=0;
            var selected=CityTripSelection.Selected;if(selected==null)return;
            var graph=GetComponent<CityRoadNetwork>();graph.Load();
            var path=graph.FindTripPath(selected);
            if(path.Count<2 || stationPrefab==null){Debug.LogError("Selected city trip is not reachable; keeping the existing shift.");CityTripSelection.Selected=null;return;}
            var director=FindFirstObjectByType<KombiShiftGameDirector>();var player=director.Vehicle;
            foreach(var station in FindObjectsByType<PassengerStation>())
            {station.ServicePoint.parent.gameObject.SetActive(false);if(station.transform!=station.ServicePoint.parent)station.gameObject.SetActive(false);}
            var root=new GameObject("Selected trip - "+selected.destination).transform;root.SetParent(transform,false);
            var points=new Transform[path.Count];
            for(int i=0;i<points.Length;i++){points[i]=new GameObject("Route "+i).transform;points[i].SetParent(root,false);points[i].position=graph.Nodes[path[i]].position;}
            var stops=new List<Transform>();
            var waiting=PlanDemand(selected,FindObjectsByType<RivalKombiAI>().Length+1);
            for(int i=0;i<selected.stopNodes.Length;i++)
            {
                int node=selected.stopNodes[i],index=path.IndexOf(node);if(index<0)continue;
                Vector3 forward=graph.Nodes[path[Mathf.Min(path.Count-1,index+1)]].position-graph.Nodes[path[Mathf.Max(0,index-1)]].position;forward.y=0;forward.Normalize();
                Vector3 left=-Vector3.Cross(Vector3.up,forward);var position=graph.Nodes[node].position;
                var go=Instantiate(stationPrefab,root);go.name=i==0?selected.origin+" Rank":i==selected.stopNodes.Length-1?selected.destination+" Terminal":node==selected.viaNode&&!string.IsNullOrEmpty(selected.via)?selected.via:selected.destination+" Stop "+i;
                // The stop and its loading line come from the measured kerb (the graph centre is only approximate),
                // so a kombi driving in the painted kerb lane is on the loading line.
                Vector3 servicePosition=graph.LanePoint(path,index),stationPosition=position+left*(graph.Nodes[node].width*.5f+1.5f);
                if(CityRoadGeometry.KerbLane(position,forward,out var lanePoint,out var kerbPoint)){servicePosition=lanePoint;stationPosition=kerbPoint+left*1.5f;}
                go.transform.SetPositionAndRotation(Ground(stationPosition),Quaternion.LookRotation(-left));
                var station=go.GetComponent<PassengerStation>();var service=station.ServicePoint;
                service.SetPositionAndRotation(Ground(servicePosition),Quaternion.LookRotation(forward));
                var people=station.People;
                bool terminal=i==selected.stopNodes.Length-1;
                // Queue sizes come from PlanDemand: every stop is busy, but the player and the two
                // rivals together can carry everyone. Benches fill first; the rest stand on the pavement.
                int wanted=terminal?0:waiting[i];
                if(!terminal&&people.Length>wanted)
                {
                    for(int n=wanted;n<people.Length;n++)if(people[n]!=null)Destroy(people[n].gameObject);
                    people=people.Take(wanted).ToArray();
                }
                if(!terminal&&people.Length>0&&people.Length<wanted)
                {
                    var demand=new List<StationPassenger>(people);
                    int benches=Mathf.Min(12,station.ArrivalSeats.Length);
                    var stationRoot=go.transform;
                    for(int n=people.Length;n<wanted;n++)
                    {
                        Transform spot;bool standing=n>=benches;
                        if(!standing)spot=station.ArrivalSeats[n];
                        else
                        {
                            int k=n-benches,row=k/8,col=k%8;
                            spot=new GameObject("Standing passenger spot "+k).transform;spot.SetParent(stationRoot,false);
                            spot.position=Ground(stationRoot.position-stationRoot.forward*(1.3f+row*.9f)+stationRoot.right*((col-3.5f)*.75f));
                            spot.rotation=stationRoot.rotation;
                        }
                        var actor=Instantiate(people[n%people.Length].gameObject,spot,false).GetComponent<StationPassenger>();
                        actor.transform.localPosition=Vector3.zero;actor.transform.localRotation=Quaternion.identity;
                        if(standing)actor.SetStandingSpot(spot);else{actor.SetWaitingSeat(spot);actor.PoseSeatedPreview();}
                        demand.Add(actor);
                    }
                    people=demand.ToArray();
                }
                if(terminal){foreach(var person in people)Destroy(person.gameObject);people=Array.Empty<StationPassenger>();}
                station.Configure(people,service,station.ArrivalSeats,terminal);
                foreach(var text in go.GetComponentsInChildren<TextMesh>())text.text=go.name.ToUpperInvariant();
                stops.Add(station.transform);
            }
            if(stops.Count<2)throw new InvalidOperationException("Selected trip needs at least two valid stops.");
            director.Configure(player,stops.ToArray(),4f);director.SetRoutePath(points);FindFirstObjectByType<KombiNavigationHud>().Configure(player,points,director);
            player.transform.SetPositionAndRotation(stops[0].GetComponent<PassengerStation>().ServicePoint.position+Vector3.up*.14f,stops[0].GetComponent<PassengerStation>().ServicePoint.rotation);
            var rigidbody=player.GetComponent<Rigidbody>();rigidbody.position=player.transform.position;rigidbody.rotation=player.transform.rotation;
            // A race to the first stop: all kombis start on the road leading to the rank, the rivals in
            // front (8 and 16 m ahead of the player), the player at the back of the grid. Whoever gets to
            // the rank first loads first.
            var rivals=FindObjectsByType<RivalKombiAI>();
            int rankIndex=path.IndexOf(selected.stopNodes[0]);
            void Park(Transform vehicle,Vector3 at,Vector3 forward)
            {
                vehicle.SetPositionAndRotation(Ground(at)+Vector3.up*.14f,Quaternion.LookRotation(forward));
                var b=vehicle.GetComponent<Rigidbody>();if(b!=null){b.position=vehicle.position;b.rotation=vehicle.rotation;}
            }
            RunUp=0f;
            // Like a sprint start: every kombi on the same start line, side by side across the road, with
            // a rival on the kerb side, the player beside it and the other rival outside. On a road too
            // narrow for three abreast, try the next start distance; failing that, two abreast and one behind.
            int count=rivals.Length+1,usedAcross=count;
            var grid=new (Vector3 point,Vector3 forward)[count];bool placed=false;
            bool Abreast(float distance,int across,float behindGap,bool relaxed=false)
            {
                if(!BeforeRank(graph,path,rankIndex,distance,out var lane,out var forward,relaxed))return false;
                if(!CityRoadGeometry.KerbLane(lane,forward,out _,out var kerb)){if(!relaxed)return false;kerb=lane+Vector3.Cross(Vector3.up,forward)*-1.3f;}
                Vector3 inward=Vector3.Cross(Vector3.up,forward);   // from the left kerb towards the road centre
                for(int k=0;k<count;k++)
                {
                    int column=k%across,row=k/across;
                    Vector3 slot=kerb+inward*(1.3f+column*2.5f)-forward*(row*behindGap);
                    // The whole kombi (about 1.9 m wide) must stand on asphalt.
                    if(!CityRoadGeometry.OnRoad(slot)||!relaxed&&(!CityRoadGeometry.OnRoad(slot+inward*1f)||!CityRoadGeometry.OnRoad(slot-inward*.9f)))return false;
                    grid[k]=(slot,forward);
                }
                return true;
            }
            // Three abreast, then two abreast, then single file; each at decreasing run-up distances.
            foreach(int across in new[]{count,2,1})
            {
                foreach(float start in new[]{150f,120f,180f,100f,80f,60f,45f,35f,28f})
                    if(Abreast(start,across,9f)){placed=true;RunUp=start;usedAcross=across;break;}
                if(placed)break;
            }
            // Last resort before ever starting at the stop: the same line-up with loose checks (the start
            // spot may be near a junction or on a narrow edge), still before the rank.
            if(!placed)
                foreach(int across in new[]{count,2,1})
                {
                    foreach(float start in new[]{120f,90f,60f,45f,30f})
                        if(Abreast(start,across,9f,true)){placed=true;RunUp=start;usedAcross=across;break;}
                    if(placed){Debug.LogWarning($"KOMBI_GRID used the loose start-line checks for {selected.origin} Rank.");break;}
                }
            if(placed)
            {
                // Slot 0 kerb side (rival), slot 1 the player, slot 2 outside (rival).
                // Single file: the rivals in front, the player at the back.
                int playerSlot=usedAcross==1?count-1:Mathf.Min(1,count-1);
                Park(player.transform,grid[playerSlot].point,grid[playerSlot].forward);
                for(int i=0,slot=0;i<rivals.Length;i++,slot++){if(slot==playerSlot)slot++;Park(rivals[i].transform,grid[slot].point,grid[slot].forward);}
                Debug.Log($"KOMBI_GRID start line {RunUp:0} m before {selected.origin} Rank, {(usedAcross>=count?"all abreast":usedAcross==2?"two abreast":"single file")}.");
            }
            else
            {
                // No clear road behind the rank: start at the rank, rivals a little way up the route.
                Debug.LogWarning($"KOMBI_GRID no clear road before {selected.origin} Rank; starting at the stop.");
                // Never put a rival past the rank (it would think there is nothing left to collect):
                // queue them in the rank bay behind the player instead.
                var service=stops[0].GetComponent<PassengerStation>().ServicePoint;
                Vector3 f=service.forward;f.y=0;f.Normalize();
                Park(player.transform,service.position,f);
                for(int i=0;i<rivals.Length;i++)Park(rivals[i].transform,service.position-f*(7.5f*(i+1)),f);
            }
            foreach(var rival in rivals)
                rival.Configure(points,stops.Select(x=>x.GetComponent<PassengerStation>()).ToArray(),KombiChallenge.RivalDelay(KombiChallenge.Selected),KombiChallenge.Selected==KombiStage.RushHour?10.5f:7.5f);
            CityTripSelection.Distance=graph.Length(path);
            // A tight clock: about 25 km/h average through town plus time to load at each stop.
            // Rush Hour has more traffic and less slack.
            bool rush=KombiChallenge.Selected==KombiStage.RushHour;
            // A short base clock (about 23 km/h average plus a little time per stop); every passenger
            // boarded (+3 s) and delivered (+8 s) extends it, so fast loading and delivering keeps you alive.
            SelectedDuration=(graph.Length(path)+RunUp)/6.5f+(stops.Count-1)*(rush?25f:30f)+(rush?30f:45f);
            // Harder routes leave less slack: 6% less time per difficulty level.
            SelectedDuration*=1f-.06f*(Mathf.Clamp(selected.difficulty,1,5)-1);
            TotalDemand=waiting.Sum();
            Active=true;Physics.SyncTransforms();
        }
        // Waiting people per stop. The total never exceeds what all the kombis can carry in one pass
        // (12 seats each, plus seats freed by riders getting off at intermediate stops), so a route can
        // always be cleared. The rank holds the biggest queue: enough to fill the player's kombi and
        // give each rival a load too.
        static int[] PlanDemand(CityTripDefinition trip,int kombis)
        {
            int count=trip.stopNodes.Length,pickups=Mathf.Max(1,count-1);
            var result=new int[count];
            bool rush=KombiChallenge.Selected==KombiStage.RushHour;
            // With intermediate stops, riders getting off free seats for the next queues.
            int capacity=pickups==1?kombis*12:Mathf.RoundToInt(kombis*12*(rush?1.3f:1.15f));
            // Always a full-capacity route: the target can only become unreachable once the rivals have
            // actually out-loaded the player, never at the start.
            int total=capacity;
            if(pickups==1){result[0]=total;return result;}
            // Rank: a full load for the front kombi, a full load for the next, half a load for the last.
            int rank=Mathf.Clamp(12*kombis-6,1,total-2*(pickups-1));
            result[0]=rank;int left=total-rank;
            for(int i=1;i<pickups;i++){int share=left/(pickups-i);result[i]=share;left-=share;}
            return result;
        }
        // A lane position on the road leading into the rank, [back] metres before the stop, following the
        // straightest road a vehicle can arrive on (through junctions if needed). The spot itself must be on
        // a plain stretch of road, clear of any junction.
        static bool BeforeRank(CityRoadNetwork graph,List<int> path,int rankIndex,float back,out Vector3 point,out Vector3 forward,bool relaxed=false)
        {
            point=default;forward=default;
            var nodes=graph.Nodes;if(rankIndex<0||rankIndex>=path.Count-1)return false;
            var trail=new List<int>{path[rankIndex+1],path[rankIndex]};
            for(int k=rankIndex-1;k>=0;k--)trail.Add(path[k]);
            float travelled=0f;for(int k=2;k<trail.Count;k++)travelled+=Vector3.Distance(nodes[trail[k-1]].position,nodes[trail[k]].position);
            while(travelled<back+6f&&trail.Count<400)
            {
                int current=trail[^1],previous=trail[^2];
                Vector3 heading=nodes[previous].position-nodes[current].position;heading.y=0;heading.Normalize();
                // Straightest road in; failing that (a T-junction behind the rank), any road that turns in.
                int best=-1;float bestDot=-.3f;
                foreach(int candidate in graph.Incoming(current))
                {
                    if(trail.Contains(candidate))continue;
                    Vector3 d=nodes[current].position-nodes[candidate].position;d.y=0;if(d.sqrMagnitude<.01f)continue;
                    float dot=Vector3.Dot(d.normalized,heading);if(dot>bestDot){bestDot=dot;best=candidate;}
                }
                if(best<0)return false;
                travelled+=Vector3.Distance(nodes[current].position,nodes[best].position);trail.Add(best);
            }
            trail.Reverse();   // travel order: ..., rank, next
            float along=0;
            for(int k=trail.Count-2;k>0;k--)
            {
                float step=Vector3.Distance(nodes[trail[k]].position,nodes[trail[k-1]].position);
                if(along+step>=back)
                {
                    if(!relaxed&&(nodes[trail[k]].junction||nodes[trail[k-1]].junction||nodes[trail[k]].roundabout||nodes[trail[k-1]].roundabout))return false;
                    float t=(back-along)/Mathf.Max(.01f,step);
                    point=Vector3.Lerp(graph.LanePoint(trail,k),graph.LanePoint(trail,k-1),t);
                    forward=nodes[trail[k]].position-nodes[trail[k-1]].position;forward.y=0;forward.Normalize();
                    if(CityRoadGeometry.KerbLane(Vector3.Lerp(nodes[trail[k]].position,nodes[trail[k-1]].position,t),forward,out var kerbLane,out _))point=kerbLane;
                    if(!relaxed)foreach(var j in CityIntersection.Active)if(j!=null&&CityRoadGeometry.Flat(j.transform.position,point)<j.radius+6f)return false;
                    return CityRoadGeometry.OnRoad(point);
                }
                along+=step;
            }
            return false;
        }
        static Vector3 Ground(Vector3 p)
        {
            var hits=Physics.RaycastAll(p+Vector3.up*1.5f,Vector3.down,5f,~0,QueryTriggerInteraction.Ignore);float y=float.NegativeInfinity;
            foreach(var hit in hits)
                if(hit.rigidbody==null&&hit.normal.y>.7f&&Mathf.Abs(hit.point.y-p.y)<1.5f&&hit.collider.GetComponentInParent<PassengerStation>()==null&&hit.collider.GetComponentInParent<CityIntersection>()==null)
                    y=Mathf.Max(y,hit.point.y+.025f);
            if(!float.IsNegativeInfinity(y))p.y=y;return p;
        }
        void OnDestroy(){Active=false;}
    }
}
