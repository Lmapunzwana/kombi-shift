"""Author the Harare kombi trip catalogue against reachable nodes of the baked existing city.

The imported city is far smaller than Harare, so real geography is mapped at one uniform scale:
- the CBD rank sits in the densest downtown street grid of the city;
- every suburb keeps its real compass bearing and its real distance from Africa Unity Square
  (OpenStreetMap coordinates), multiplied by SCALE game metres per real kilometre;
- Chitungwiza, a satellite town far beyond the rest, is placed at the farthest reachable road on its bearing.

Routes follow the real hub-and-spoke pattern: CBD <-> suburb in both directions, plus short
cross-town hops only between neighbouring suburbs on the same side of town (for example
Highfield <-> Glen View). A trip such as Highfield -> Borrowdale must go via the CBD.
Fares use real kilometres and 2026 Harare kombi fares (about US$1 short, up to US$2-3 long/peak).
"""
import json,heapq,math
from pathlib import Path

SCALE=40.0              # game metres per real kilometre (1 game metre ~ 25 real metres)
NEIGHBOUR_KM=7.0        # cross-town hops only between suburbs this close...
MIN_HOP_KM=2.0          # ...but not so close that riders would simply walk
ROAD_DETOUR=1.2          # real road distance / straight-line distance in Harare
STOP_SPACING=100.0      # game metres between roadside stops (~2.5 real km)
NEIGHBOUR_BEARING=35.0  # ...and on the same side of town (bearing from the CBD, degrees)
PLACES={  # OpenStreetMap Nominatim, November 2026
 'CBD':(-17.8293134,31.0520231),        # Africa Unity Square
 'Mbare':(-17.8633131,31.0344940),
 'Avondale':(-17.7931510,31.0360581),
 'Borrowdale':(-17.7572989,31.1080957),
 'Highfield':(-17.8913239,30.9860534),
 'Glen View':(-17.9094411,30.9433615),
 'Budiriro':(-17.8971125,30.9347969),
 'Kuwadzana':(-17.8280918,30.9188093),
 'Hatfield':(-17.8784161,31.0858351),
 'Chitungwiza':(-18.0143462,31.0726737),
 'Glen Norah':(-17.9050147,30.9688543),
 'Warren Park':(-17.8332680,30.9621710),
 'Mufakose':(-17.8675815,30.9250733),
 'Kambuzuma':(-17.8530661,30.9736166),
 'Dzivarasekwa':(-17.8089092,30.9301643),
 'Mabvuku':(-17.8346655,31.1877221),
 'Tafara':(-17.8410516,31.2039677),
 'Epworth':(-17.8877361,31.1567970),
 'Waterfalls':(-17.8972286,31.0203457),
 'Mount Pleasant':(-17.7732889,31.0528051),
 'Greendale':(-17.8127996,31.1279185),
 'Marlborough':(-17.7452707,31.0162199),
 'Mabelreign':(-17.7823193,31.0007677),
 'Hopley':(-17.9342930,30.9922097),
}
EDGE_OF_MAP={'Chitungwiza'}   # satellite town: always the farthest road on its bearing
EDGE_TOLERANCE=60.0           # any other suburb whose scaled spot is off the road map is clipped the same way

root=Path(__file__).resolve().parents[1];data=json.loads((root/'Assets/Resources/CityRoadNetwork.json').read_text());nodes=data['nodes']
def pos(i):p=nodes[i]['position'];return (p['x'],p['y'],p['z'])
def flat(i):p=nodes[i]['position'];return (p['x'],p['z'])
def distance(a,b):return math.dist(pos(a),pos(b))
def path(a,b):
 q=[(0,a)];cost={a:0};previous={}
 while q:
  _,i=heapq.heappop(q)
  if i==b:
   result=[b]
   while result[-1] in previous:result.append(previous[result[-1]])
   return result[::-1]
  for n in nodes[i]['links']:
   new=cost[i]+distance(i,n)
   if new<cost.get(n,math.inf):cost[n]=new;previous[n]=i;heapq.heappush(q,(new+distance(n,b),n))
 return []
def length(route):return sum(distance(a,b) for a,b in zip(route[:-1],route[1:]))
# Mirror of CityRoadNetwork.FindDirectedPath: no U-turns, no turns sharper than 145 degrees.
def directed(start,goal,heading):
 C=len(nodes);q=[(0,start)];cost={start:0};parent={}
 def turn(u,v):
  lu=math.hypot(u[0],u[2]);lv=math.hypot(v[0],v[2])
  if lu<1e-6 or lv<1e-6:return 0
  return math.degrees(math.acos(max(-1,min(1,(u[0]*v[0]+u[2]*v[2])/lu/lv))))
 while q:
  _,state=heapq.heappop(q);current=state%C;previous=state//C-1
  if current==goal:
   result=[current]
   while state in parent:state=parent[state];result.append(state%C)
   return result[::-1]
  for n in nodes[current]['links']:
   if n==previous:continue
   d=[pos(n)[k]-pos(current)[k] for k in range(3)];d[1]=0
   if previous<0 and heading and math.hypot(heading[0],heading[2])>.3:
    if (d[0]*heading[0]+d[2]*heading[2])/max(1e-6,math.hypot(d[0],d[2])*math.hypot(heading[0],heading[2]))<-.35:continue
   if previous>=0 and turn([pos(current)[k]-pos(previous)[k] for k in range(3)],d)>145:continue
   ns=(current+1)*C+n;c=cost[state]+distance(current,n)/max(3,nodes[n]['speedLimit']/3.6)
   if ns in cost and cost[ns]<=c:continue
   cost[ns]=c;parent[ns]=state;heapq.heappush(q,(c+distance(n,goal)/25,ns))
 return []
def drivable(stops):
 heading=None
 for a,b in zip(stops[:-1],stops[1:]):
  leg=directed(a,b,heading) if a!=b else []
  if len(leg)<2:return False
  heading=[pos(leg[-1])[k]-pos(leg[-2])[k] for k in range(3)]
 return True

junctions=[i for i,n in enumerate(nodes) if n['component']==0 and n['junction']]
def safe_stop(i):
 n=nodes[i]
 if n['component']!=0 or len(n['links'])!=2 or n['width']<6 or n.get('roundabout'):return False
 a,b=(pos(j) for j in n['links']);p=pos(i);u=[a[k]-p[k] for k in range(3)];v=[b[k]-p[k] for k in range(3)]
 if sum(x*y for x,y in zip(u,v))/max(.001,math.sqrt(sum(x*x for x in u)*sum(x*x for x in v)))>-.9:return False
 return not any(distance(i,j)<25 for j in junctions)
valid=[i for i in range(len(nodes)) if safe_stop(i)]

# Real geography: east/north kilometres from the CBD.
la0,lo0=PLACES['CBD']
def real_offset(name):
 la,lo=PLACES[name];return ((lo-lo0)*111.32*math.cos(math.radians(la0)),(la-la0)*110.57)
def real_km(a,b):
 (ea,na),(eb,nb)=real_offset(a),real_offset(b);return math.hypot(ea-eb,na-nb)
def bearing(name):
 e,n=real_offset(name);return math.degrees(math.atan2(e,n))%360

# CBD: the stop-safe node nearest the densest junction grid (downtown), not the old spawn point.
downtown=max(junctions,key=lambda j:sum(math.dist(flat(j),flat(k))<250 for k in junctions))
cbd=min(valid,key=lambda i:math.dist(flat(i),flat(downtown)))
def connected(a,b):return len(path(a,b))>1 and len(path(b,a))>1
node={'CBD':cbd};used={cbd}
for name in sorted((p for p in PLACES if p!='CBD'),key=lambda p:real_km('CBD',p)):
 e,n=real_offset(name);ox,oz=flat(cbd)
 target=(ox+e*SCALE,oz+n*SCALE)
 if name in EDGE_OF_MAP or min(math.dist(flat(i),target) for i in valid)>EDGE_TOLERANCE:
  # Farthest reachable stop within 12 degrees of the real bearing.
  def off(i):
   dx,dz=flat(i)[0]-ox,flat(i)[1]-oz;return abs((math.degrees(math.atan2(dx,dz))-bearing(name)+180)%360-180)
  candidates=sorted((i for i in valid if i not in used and off(i)<12),key=lambda i:-math.dist(flat(i),flat(cbd)))
 else:
  target=(ox+e*SCALE,oz+n*SCALE)
  candidates=sorted((i for i in valid if i not in used),key=lambda i:math.dist(flat(i),target))
  # Among stops within 60 m of the scaled position, prefer the most direct road from town.
  near=[i for i in candidates if math.dist(flat(i),target)<60 and connected(cbd,i)]
  if near:candidates=sorted(near,key=lambda i:length(path(cbd,i))+length(path(i,cbd))+2*math.dist(flat(i),target))+candidates
 chosen=next(i for i in candidates[:400] if all(math.dist(flat(i),flat(node[o]))>40 for o in node) and connected(cbd,i))
 node[name]=chosen;used.add(chosen)

def stops_along(route,destination):
 stops=[route[0]];travelled=0
 for a,b in zip(route[:-1],route[1:]):
  travelled+=distance(a,b)
  if travelled>=STOP_SPACING and b in valid and distance(b,destination)>60 and distance(b,route[0])>50 and all(distance(b,x)>50 for x in stops):
   stops.append(b);travelled=0
 stops.append(destination);return stops
def fare_model(km):
 # 2026 Harare: ~US$1 for short town routes, US$1.50-2 for far suburbs/Chitungwiza; peaks up to ~US$3.
 return {'baseFare':.6,'perKilometre':.06,'minFare':1.,'maxFare':3.,'peakMultiplier':1.3}

def trip(origin,destination,tid,via=None):
 if via:
  first=path(node[origin],node[via]);second=path(node[via],node[destination])
  route=first+second[1:]
  stops=stops_along(first,node[via])+stops_along(second,node[destination])[1:]
  km=real_km(origin,via)+real_km(via,destination)
 else:
  route=path(node[origin],node[destination]);stops=stops_along(route,node[destination])
  km=real_km(origin,destination)
 # Each trip reports real road kilometres, even where the city edge compresses the drive (Chitungwiza).
 road_km=km*ROAD_DETOUR;scale=road_km*1000/max(1.,length(route))
 description=f"{origin} to {destination}: about {road_km:.0f} km by road in Harare ({km:.1f} km straight line)." 
 if via:description=f"{origin} to {destination} via {via}: about {road_km:.0f} km by road, stopping at {via} on the way."
 entry={'id':tid,'origin':origin,'destination':destination,'via':via or '','viaNode':node[via] if via else -1,'description':description,
  'originNode':node[origin],'destinationNode':node[destination],'stopNodes':stops,
  'expectedPassengers':min(30,max(12,(len(stops)-1)*6)),'difficulty':min(5,1+int(km//5)),
  'realMetresPerMetre':round(scale,2),'realKilometres':round(road_km,1)}
 entry.update(fare_model(km));return entry

suburbs=[p for p in PLACES if p!='CBD']
trips=[]
for s in sorted(suburbs,key=lambda p:real_km('CBD',p)):
 trips.append(trip('CBD',s,s.lower()))           # outbound ids stay stable ('mbare', 'highfield', ...)
 trips.append(trip(s,'CBD',s.lower()+'-cbd'))
neighbours=[]
for i,a in enumerate(suburbs):
 for b in suburbs[i+1:]:
  turn=abs((bearing(a)-bearing(b)+180)%360-180)
  if MIN_HOP_KM<=real_km(a,b)<=NEIGHBOUR_KM and turn<=NEIGHBOUR_BEARING:
   neighbours.append((a,b));trips.append(trip(a,b,f"{a.lower()}-{b.lower()}"));trips.append(trip(b,a,f"{b.lower()}-{a.lower()}"))

# Through routes: a far suburb reached from town by way of a nearer neighbour on the same side
# (e.g. CBD -> Glen View via Highfield), in both directions.
via_routes=[]
for x in suburbs:
 options=[y for a,b in neighbours for y in ((a,) if b==x else (b,) if a==x else ())
          if real_km('CBD',y)<real_km('CBD',x)-1.5 and abs((bearing(x)-bearing(y)+180)%360-180)<=25]
 if not options:continue
 y=min(options,key=lambda y:real_km('CBD',y)+real_km(y,x)-real_km('CBD',x))
 via_routes.append((x,y))
 trips.append(trip('CBD',x,f"{x.lower()}-via-{y.lower()}",via=y))
 trips.append(trip(x,'CBD',f"{x.lower()}-cbd-via-{y.lower()}",via=y))

dropped=[t['id'] for t in trips if not drivable(t['stopNodes'])]
trips=[t for t in trips if t['id'] not in dropped]
print('dropped (needs a U-turn the game forbids)',dropped)
catalog={'hub':'CBD','realMetresPerMetre':1000/SCALE,'trips':trips}
(root/'Assets/Resources/CityTrips.json').write_text(json.dumps(catalog,indent=2))
print('CBD node',cbd,flat(cbd))
for s in sorted(suburbs,key=lambda p:real_km('CBD',p)):
 ox,oz=flat(cbd);x,z=flat(node[s]);gb=math.degrees(math.atan2(x-ox,z-oz))%360
 print(f"{s:12s} real {real_km('CBD',s):5.1f} km @{bearing(s):4.0f}  game {math.dist((x,z),(ox,oz)):5.0f} m @{gb:4.0f}  road {length(path(cbd,node[s])):5.0f} m")
print('neighbour hops',neighbours);print('via routes',via_routes);print(len(trips),'trips')
