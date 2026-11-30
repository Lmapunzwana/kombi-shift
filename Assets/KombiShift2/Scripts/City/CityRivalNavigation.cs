using System.Collections.Generic;
using UnityEngine;
namespace KombiShift2.City
{
    // Rival route following. A* over the road graph gives the nodes; the rival steers at a point some
    // way ahead on that path (further at speed), so at 100 km/h it never overshoots a node and swings
    // back for it. Nodes already passed are skipped, a rival far off its path re-plans from where it
    // is, and every steering point is moved into the measured kerb lane so it stays on the asphalt
    // in the painted lane.
    public sealed class CityRivalNavigation : MonoBehaviour
    {
        CityRoadNetwork graph;List<int> path=new();int index;Vector3 target;float nextPlan;Rigidbody body;
        readonly Dictionary<long,Vector3> lanes=new();
        public CityRoadNode Node=>graph!=null&&path.Count>0?graph.Nodes[path[Mathf.Clamp(index,0,path.Count-1)]]:null;
        public bool HasPath=>graph==null||path.Count>=2;
        public void Replan(){target=new Vector3(1e6f,0f,1e6f);nextPlan=0f;}
        public Vector3 Point(Transform service){return Point(service.position,service.forward);}

        Vector3 Lane(int i)
        {
            int node=path[i];
            // Keyed by direction of travel: the two directions of a road use opposite kerbs.
            bool last=i+1>=path.Count;
            long key=((long)node<<32)|(last?0x80000000L|(uint)path[Mathf.Max(0,i-1)]:(uint)path[i+1]);
            if(lanes.TryGetValue(key,out var cached))return cached;
            Vector3 forward=graph.Nodes[path[Mathf.Min(i+1,path.Count-1)]].position-graph.Nodes[path[Mathf.Max(0,i-1)]].position;forward.y=0f;
            Vector3 lane=graph.LanePoint(path,i);
            // Junction nodes keep the graph lane; plain road snaps to the measured kerb lane.
            if(!graph.Nodes[node].junction&&!graph.Nodes[node].roundabout&&forward.sqrMagnitude>.01f&&CityRoadGeometry.KerbLane(graph.Nodes[node].position,forward,out var measured,out _)&&(measured-lane).sqrMagnitude<16f)lane=measured;
            if(lanes.Count>4000)lanes.Clear();
            lanes[key]=lane;return lane;
        }

        Vector3 Point(Vector3 destination,Vector3 heading)
        {
            graph??=CityRoadNetwork.Active;body??=GetComponent<Rigidbody>();
            if(graph==null)return destination;
            bool destinationChanged=(destination-target).sqrMagnitude>16f;
            bool lostPath=path.Count<2&&Time.time>=nextPlan;
            // Off the planned road (pushed wide, recovered, or took a different street): plan again.
            bool offPath=path.Count>=2&&Time.time>=nextPlan&&FlatDistance(Lane(Mathf.Clamp(index,0,path.Count-1)),transform.position)>22f;
            if(destinationChanged||lostPath||offPath)
            {
                int goal=graph.Nearest(destination,0);
                var candidate=graph.FindApproachPath(graph.Nearest(transform.position,0),goal,heading,transform.forward);
                // No U-turn-free route from the nearest node (it can be just behind the kombi): plan from points ahead.
                foreach(float ahead in new[]{6f,12f,20f,32f}){if(candidate.Count>=2)break;candidate=graph.FindApproachPath(graph.Nearest(transform.position+transform.forward*ahead,0),goal,heading,transform.forward);}
                if(candidate.Count<2)candidate=graph.FindPath(graph.Nearest(transform.position+transform.forward*12f,0),goal);
                target=destination;nextPlan=Time.time+1.5f;
                if(candidate.Count>=2){path=candidate;index=1;}
                else {path.Clear();index=0;}
            }
            if(path.Count<2)return transform.position;
            float speed=body!=null?body.linearVelocity.magnitude:0f;
            // Skip nodes reached or already behind the kombi.
            while(index<path.Count-1)
            {
                Vector3 d=Lane(index)-transform.position;d.y=0f;
                if(d.magnitude<3.5f+speed*.3f||(Vector3.Dot(d,transform.forward)<0f&&d.magnitude<25f))index++;
                else break;
            }
            if(index>=path.Count-2&&FlatDistance(transform.position,destination)<12f)return destination;
            // Pure pursuit: steer at the path point [lookahead] metres ahead.
            float lookahead=Mathf.Clamp(5f+speed*.7f,6f,24f),travelled=FlatDistance(transform.position,Lane(index));
            int k=index;
            while(k<path.Count-1&&travelled<lookahead){travelled+=FlatDistance(Lane(k),Lane(k+1));k++;}
            return Lane(k);
        }
        static float FlatDistance(Vector3 a,Vector3 b){a.y=b.y=0f;return Vector3.Distance(a,b);}
    }
}
