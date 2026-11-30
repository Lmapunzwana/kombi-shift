using System;
using System.Collections.Generic;
using KombiShift2.City;
using System.Linq;
using KombiShift2.Gameplay;
using UnityEngine;
namespace KombiShift2.UI
{
    public sealed class KombiTripMarket : MonoBehaviour
    {
        public bool IsOpen {get;private set;}
        public event Action StartRequested;
        CityRoadNetwork graph;CityTripDefinition[] trips;float[] distances;List<int>[] paths;int selected;List<int> route=new();string location="CBD";public string Location=>location;public int TripCount=>trips?.Length??0;bool standings;KombiDayReport report;public KombiDayReport LastReport=>report;Vector2 scroll,pan;float zoom=1;string problem;
        GUIStyle heading,body,small,cardStyle,startStyle;Texture2D pixel,topology;Bounds mapBounds;Color32[] baseMap,routeMap;
        public void Open()
        {
            if(graph==null){var go=new GameObject("Trip market road graph");go.transform.SetParent(transform);graph=go.AddComponent<CityRoadNetwork>();graph.Load();}
            if(topology==null)BakeMap();
            KombiChallenge.Selected=KombiCareer.CurrentStage;location=CityTripSelection.CurrentLocation;trips=KombiStars.Ordered(location);selected=Mathf.Clamp(selected,0,Math.Max(0,trips.Length-1));distances=new float[trips.Length];paths=new List<int>[trips.Length];
            for(int i=0;i<trips.Length;i++){paths[i]=graph.FindTripPath(trips[i]);distances[i]=graph.Length(paths[i]);}
            openedFrame=Time.frameCount;IsOpen=true;Select(Mathf.Clamp(selected,0,Math.Max(0,trips.Length-1)));
        }
        public bool SelectTrip(string id)
        {if(!IsOpen)Open();int index=Array.FindIndex(trips,t=>t.id==id);if(index<0)return false;Select(index);return problem==null;}
        public bool StartSelected()
        {
            if(!IsOpen||problem!=null||trips==null||trips.Length==0||(KombiCareer.DayOver&&!Application.isBatchMode))return false;
            if(!KombiStars.Unlocked(trips[selected])&&!Application.isBatchMode)return false;
            KombiChallenge.Selected=KombiCareer.CurrentStage;
            CityTripSelection.Selected=trips[selected];CityTripSelection.Distance=distances[selected];IsOpen=false;StartRequested?.Invoke();return true;
        }
        void Select(int index)
        {
            selected=index;route=new List<int>();problem=null;
            if(trips.Length==0){problem="City routes have not been baked. Return to the title.";return;}
            var trip=trips[index];route=paths[index];
            if(route.Count<2)problem="This route is disconnected and cannot be started.";
            else if(!KombiStars.Unlocked(trip)&&!Application.isBatchMode)problem=$"LOCKED - win {KombiStars.Previous(trip).Label} first to open this route.";
            BakeSelectedRoute();
        }
        float endDayArmedUntil;int openedFrame=-1;
        void Update()
        {
            // The press that opened the market must not also start a trip.
            if(!IsOpen||Time.frameCount==openedFrame)return;
            if(KombiInput.BackPressed){if(report!=null)report=null;else if(standings)standings=false;else IsOpen=false;return;}
            if(report!=null){if(KombiInput.ConfirmPressed)report=null;return;}
            int move=KombiInput.NavigateVertical;
            if(move!=0&&trips!=null&&trips.Length>0){Select((selected+move+trips.Length)%trips.Length);scroll.y=Mathf.Clamp(selected*90-180,0,Mathf.Max(0,trips.Length*90-487));}
            if(KombiInput.ConfirmPressed)StartSelected();
            if(KombiInput.TertiaryPressed)standings=!standings;
            // Ending the day cannot be undone: the gamepad needs X twice within two seconds.
            if(KombiInput.SecondaryPressed){if(Time.unscaledTime<endDayArmedUntil){endDayArmedUntil=0;EndDay();}else endDayArmedUntil=Time.unscaledTime+2f;}
        }
        // Hand the day's takings to the owner and settle the crews' standings.
        public KombiDayReport EndDay(){report=KombiCareer.EndDay();standings=false;KombiChallenge.Selected=KombiCareer.CurrentStage;return report;}
        void OnGUI()
        {
            if(!IsOpen)return;
            if(pixel==null){pixel=new Texture2D(1,1);pixel.SetPixel(0,0,Color.white);pixel.Apply();// Same type and flat shapes as every other screen (KombiUI); no default Unity skin.
                heading=new GUIStyle(GUI.skin.label){font=KombiUI.Display,fontSize=34};heading.normal.textColor=KombiUI.Chalk;
                body=new GUIStyle(GUI.skin.label){font=KombiUI.Text,fontSize=19,wordWrap=true,richText=true};body.normal.textColor=KombiUI.Chalk;
                small=new GUIStyle(GUI.skin.label){font=KombiUI.Text,fontSize=16,wordWrap=true};small.normal.textColor=KombiUI.Muted;
                cardStyle=new GUIStyle(GUI.skin.button){font=KombiUI.Text,fontSize=18,alignment=TextAnchor.MiddleLeft,padding=new RectOffset(18,10,6,6),border=new RectOffset(0,0,0,0)};
                cardStyle.normal.background=cardStyle.hover.background=cardStyle.active.background=cardStyle.focused.background=KombiUI.Pixel;
                cardStyle.normal.textColor=cardStyle.hover.textColor=cardStyle.active.textColor=KombiUI.Chalk;
                startStyle=new GUIStyle(GUI.skin.label){font=KombiUI.Display,fontSize=30,alignment=TextAnchor.MiddleCenter};startStyle.normal.textColor=new Color(.06f,.09f,.1f);}
            float scale=Mathf.Min(Screen.width/1280f,Screen.height/800f);var matrix=GUI.matrix;Fill(new Rect(0,0,Screen.width,Screen.height),new Color(.025f,.045f,.055f));GUI.matrix=Matrix4x4.TRS(new Vector3((Screen.width-1280*scale)*.5f,(Screen.height-800*scale)*.5f,0),Quaternion.identity,Vector3.one*scale);
            // The handover report is modal: nothing underneath it takes clicks.
            if(report!=null){Fill(new Rect(0,0,1280,800),new Color(.025f,.045f,.055f));DrawReport();GUI.matrix=matrix;return;}
            Fill(new Rect(0,0,1280,800),new Color(.025f,.045f,.055f));
            // Clean header: one title, one quiet line, two plain buttons.
            GUI.Label(new Rect(40,26,720,52),"CHOOSE A ROUTE",heading);
            GUI.Label(new Rect(42,74,900,24),$"From {location}   ·   {KombiCareer.Clock} {(KombiCareer.IsPeak?"peak":"off-peak")}   ·   {KombiStars.Total} stars",small);
            if(KombiUI.Button(new Rect(1000,30,120,40),standings?"Map":"Standings"))standings=!standings;
            if(KombiCareer.DayOver&&KombiUI.Button(new Rect(860,30,130,40),"End day",true))EndDay();
            if(KombiUI.Button(new Rect(1130,30,110,40),"Back"))IsOpen=false;
            // Route list: name and stars only; locked routes are dimmed.
            scroll=GUI.BeginScrollView(new Rect(40,120,360,560),scroll,new Rect(0,0,340,(trips?.Length??0)*62));
            for(int i=0;i<(trips?.Length??0);i++)
            {
                var trip=trips[i];bool open=KombiStars.Unlocked(trip);Rect row=new(0,i*62,340,56);
                if(i==selected){KombiUI.Fill(row,new Color(1f,1f,1f,.06f));KombiUI.Fill(new Rect(0,row.y+10,4,36),KombiUI.Amber);}
                KombiUI.Label(new Rect(18,row.y+4,240,28),trip.Label,body,!open?new Color(1f,1f,1f,.3f):i==selected?KombiUI.Amber:KombiUI.Chalk);
                KombiUI.Label(new Rect(18,row.y+30,240,22),open?$"Route {i+1}":"Locked",small,KombiUI.Muted);
                if(open)KombiStars.Draw(new Rect(262,row.y+16,72,24),KombiStars.Get(trip.id));
                if(Event.current.type==EventType.MouseDown&&row.Contains(Event.current.mousePosition)){Select(i);Event.current.Use();}
            }
            GUI.EndScrollView();
            Rect map=new(430,120,810,480);Fill(map,new Color(.065f,.1f,.12f));
            if(map.Contains(Event.current.mousePosition))
            {
                if(Event.current.type==EventType.ScrollWheel){zoom=Mathf.Clamp(zoom*Mathf.Exp(-Event.current.delta.y*.08f),.7f,5f);Event.current.Use();}
                if(Event.current.type==EventType.MouseDrag){pan+=Event.current.delta;Event.current.Use();}
            }
            if(standings)DrawStandings(map);else DrawMap(map);
            // Under the map: the route name, one line of facts, and one Start button. Nothing else.
            if(trips!=null&&trips.Length>0)
            {
                var trip=trips[selected];float distance=graph.Length(route),fare=trip.Fare(distance,KombiChallenge.Selected);
                bool open=KombiStars.Unlocked(trip);
                GUI.Label(new Rect(430,622,560,48),trip.Label.ToUpperInvariant(),heading);
                KombiStars.Draw(new Rect(430,672,90,28),KombiStars.Get(trip.id));
                string facts=problem??$"{trip.RealKilometres(distance):0.0} km   ·   {Mathf.Max(0,(trip.stopNodes?.Length??2)-1)} stops   ·   ${fare:0.00} a fare   ·   level {trip.difficulty}";
                KombiUI.Label(new Rect(532,674,520,28),facts,body,problem!=null?KombiUI.Fail:KombiUI.Muted);
                bool can=problem==null&&!KombiCareer.DayOver&&open;
                if(KombiUI.Button(new Rect(1040,630,200,64),KombiCareer.DayOver?"Day over":"Start",true,can))StartSelected();
            }
            KombiUI.Label(new Rect(430,744,810,22),KombiInput.GamepadConnected?"D-PAD  CHOOSE      A  START      B  BACK":"UP / DOWN  CHOOSE      ENTER  START      ESC  BACK      SCROLL  ZOOM MAP",small,KombiUI.Muted);
            GUI.matrix=matrix;
        }
        // Weekly crew standings beside the selected route's local top ten.
        void DrawStandings(Rect rect)
        {
            Fill(rect,new Color(.045f,.07f,.085f));
            GUI.Label(new Rect(rect.x+20,rect.y+12,400,30),$"WEEK {KombiCareer.Week} STANDINGS",heading);
            GUI.Label(new Rect(rect.x+20,rect.y+48,420,22),"Crew                       Week take-home   Today net   Days on target",small);
            float y=rect.y+74;int rank=1;
            foreach(var crew in KombiCareer.Standings)
            {
                if(crew.player)Fill(new Rect(rect.x+14,y-2,420,26),new Color(.2f,.32f,.36f));
                GUI.color=crew.Colour;GUI.Label(new Rect(rect.x+20,y,200,24),$"{rank++}. {crew.name}",small);GUI.color=Color.white;
                GUI.Label(new Rect(rect.x+220,y,220,24),$"${crew.weekTakeHome:0.00}      ${crew.DayNet:0.00}      {crew.daysOnTarget}/{KombiCareer.DaysPerWeek}",small);
                y+=28;
            }
            GUI.Label(new Rect(rect.x+20,y+8,420,60),"Take-home is what is left after diesel, fines, repairs and the owner's $"+KombiCareer.OwnerTarget.ToString("0")+" a day. Rivals on your road are credited with what they actually carry.",small);
            if(KombiCareer.Champions.Count>0)GUI.Label(new Rect(rect.x+20,y+70,420,60),"Past weeks: "+string.Join("   ",KombiCareer.Champions.Take(3)),small);
            float x=rect.x+470;var trip=trips!=null&&trips.Length>0?trips[selected]:null;
            GUI.Label(new Rect(x,rect.y+12,360,30),"ROUTE RECORDS",heading);
            if(trip==null)return;
            GUI.Label(new Rect(x,rect.y+48,360,22),trip.origin+" → "+trip.destination+"  (top "+KombiCareer.RecordsPerRoute+", this machine)",small);
            y=rect.y+74;rank=1;
            foreach(var r in KombiCareer.Records(trip.id)){GUI.Label(new Rect(x,y,360,24),$"{rank++}. ${r.net:0.00} net   {r.delivered} delivered   W{r.week} D{r.day}",small);y+=26;}
            if(rank==1)GUI.Label(new Rect(x,y,360,24),"No finished runs yet.",small);
        }
        void DrawReport()
        {
            Fill(new Rect(0,0,1280,800),new Color(.01f,.02f,.025f,.9f));
            Rect panel=new(290,120,700,520);Fill(panel,new Color(.04f,.065f,.076f));Fill(new Rect(panel.x,panel.y,700,4),new Color(.96f,.66f,.22f));
            var l=report.ledger;
            GUI.Label(new Rect(panel.x+30,panel.y+20,640,40),$"DAY {report.day} HANDOVER  /  WEEK {report.week}",heading);
            string lines=$"Trips {l.trips}   ·   Passengers {l.passengers}\nFares taken ${l.gross:0.00}\nDiesel −${l.fuel:0.00}   Fines −${l.fines:0.00}   Repairs −${l.repairs:0.00}\nOwner's target ${report.target:0.00}: handed over ${report.handedOver:0.00}\n\n"+
                (report.metTarget?$"TARGET MET. You take home ${report.takeHome:0.00}.":$"SHORT BY ${-report.takeHome:0.00}. The owner takes it from your week.");
            GUI.Label(new Rect(panel.x+30,panel.y+72,640,170),lines,body);
            float y=panel.y+250;int rank=1;
            GUI.Label(new Rect(panel.x+30,y,640,24),"WEEK STANDINGS",small);y+=24;
            foreach(var crew in report.standings){GUI.color=crew.Colour;GUI.Label(new Rect(panel.x+30,y,640,22),$"{rank++}. {crew.name}  {crew.plate}   ${crew.weekTakeHome:0.00}   ({crew.daysOnTarget} days on target)",small);GUI.color=Color.white;y+=22;}
            if(report.weekEnded)GUI.Label(new Rect(panel.x+30,y+6,640,24),$"Week over: {report.weekWinner} is driver of the week. A new week starts.",small);
            if(KombiUI.Button(new Rect(panel.x+30,panel.yMax-58,640,42),$"Start day {KombiCareer.Day}  ({KombiCareer.Clock}, from {location})",true))report=null;
        }
        void DrawMap(Rect rect)
        {
            if(graph.Nodes.Length==0)return;
            Bounds bounds=mapBounds;
            float factor=Mathf.Min((rect.width-35)/Mathf.Max(1,bounds.size.x),(rect.height-35)/Mathf.Max(1,bounds.size.z))*zoom;
            Vector2 Map(Vector3 p)=>rect.center+pan+new Vector2(p.x-bounds.center.x,-p.z+bounds.center.z)*factor;
            GUI.BeginGroup(rect);Vector2 Local(Vector3 p)=>Map(p)-rect.position;
            GUI.DrawTexture(new Rect(rect.width*.5f+pan.x-bounds.size.x*factor*.5f,rect.height*.5f+pan.y-bounds.size.z*factor*.5f,bounds.size.x*factor,bounds.size.z*factor),topology);
            GUI.EndGroup();
        }
        void BakeMap()
        {
            if(graph.Nodes.Length==0)return;
            mapBounds=new Bounds(graph.Nodes[0].position,Vector3.zero);foreach(var node in graph.Nodes)mapBounds.Encapsulate(node.position);
            const int size=1024;var pixels=new Color32[size*size];var background=new Color32(17,26,31,255);for(int i=0;i<pixels.Length;i++)pixels[i]=background;
            Vector2Int Map(Vector3 p)=>new(Mathf.RoundToInt((p.x-mapBounds.min.x)/mapBounds.size.x*(size-1)),Mathf.RoundToInt((p.z-mapBounds.min.z)/mapBounds.size.z*(size-1)));
            for(int i=0;i<graph.Nodes.Length;i++)foreach(int next in graph.Nodes[i].links)
            {
                if(next<i)continue;var a=Map(graph.Nodes[i].position);var b=Map(graph.Nodes[next].position);int steps=Mathf.Max(Mathf.Abs(b.x-a.x),Mathf.Abs(b.y-a.y));
                for(int t=0;t<=steps;t++){float blend=steps==0?0:(float)t/steps;int x=Mathf.RoundToInt(Mathf.Lerp(a.x,b.x,blend)),y=Mathf.RoundToInt(Mathf.Lerp(a.y,b.y,blend));for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)if(x+dx>=0&&x+dx<size&&y+dy>=0&&y+dy<size)pixels[(y+dy)*size+x+dx]=new Color32(98,129,138,255);}
            }
            baseMap=pixels;routeMap=new Color32[pixels.Length];
            topology=new Texture2D(size,size,TextureFormat.RGB24,false);topology.SetPixels32(pixels);topology.Apply();
        }
        void BakeSelectedRoute()
        {
            if(topology==null||baseMap==null)return;Array.Copy(baseMap,routeMap,baseMap.Length);const int size=1024;
            Vector2Int Map(Vector3 p)=>new(Mathf.RoundToInt((p.x-mapBounds.min.x)/mapBounds.size.x*(size-1)),Mathf.RoundToInt((p.z-mapBounds.min.z)/mapBounds.size.z*(size-1)));
            void Dot(Vector2Int p,int radius,Color32 color){for(int y=-radius;y<=radius;y++)for(int x=-radius;x<=radius;x++){int px=p.x+x,py=p.y+y;if(px>=0&&px<size&&py>=0&&py<size)routeMap[py*size+px]=color;}}
            for(int i=1;i<route.Count;i++)
            {
                var a=Map(graph.Nodes[route[i-1]].position);var b=Map(graph.Nodes[route[i]].position);int steps=Mathf.Max(Mathf.Abs(b.x-a.x),Mathf.Abs(b.y-a.y));
                for(int t=0;t<=steps;t++){float blend=steps==0?0:(float)t/steps;Dot(new Vector2Int(Mathf.RoundToInt(Mathf.Lerp(a.x,b.x,blend)),Mathf.RoundToInt(Mathf.Lerp(a.y,b.y,blend))),2,new Color32(255,190,65,255));}
            }
            if(route.Count>0)
            {
                foreach(int stop in trips[selected].stopNodes??Array.Empty<int>())Dot(Map(graph.Nodes[stop].position),4,new Color32(235,240,240,255));
                Dot(Map(graph.Nodes[route[0]].position),7,new Color32(50,215,230,255));Dot(Map(graph.Nodes[route[route.Count-1]].position),7,new Color32(50,235,105,255));
            }
            topology.SetPixels32(routeMap);topology.Apply();
        }
        void Fill(Rect rect,Color color){GUI.color=color;GUI.DrawTexture(rect,pixel);GUI.color=Color.white;}
        void OnDestroy(){if(pixel!=null)Destroy(pixel);if(topology!=null)Destroy(topology);}
    }
}
