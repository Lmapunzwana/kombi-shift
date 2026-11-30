Shader "Kombi Shift/City Asphalt World"
{
 Properties {
  _MainTex("Worn asphalt",2D)="white"{}
  _BumpMap("Normal",2D)="bump"{}
  _RoughnessMap("Roughness",2D)="white"{}
  _OcclusionMap("Occlusion",2D)="white"{}
  _Color("Tint",Color)=(.7,.7,.7,1)
  _MetresPerTile("Metres per tile",Float)=4
 }
 SubShader {
  Tags {"RenderType"="Opaque"}
  CGPROGRAM
  #pragma surface surf Standard fullforwardshadows
  #pragma target 3.0
  #pragma multi_compile_instancing
  sampler2D _MainTex,_BumpMap,_RoughnessMap,_OcclusionMap;
  fixed4 _Color;float _MetresPerTile;
  // Nearest potholes, published by CityPotholeShading: xyz centre, w radius / x depth, y seed, z water, w broken-edge mesh.
  #define MAX_POTHOLES 48
  float4 _KombiPotholes[MAX_POTHOLES];
  float4 _KombiPotholeData[MAX_POTHOLES];
  float _KombiPotholeCount;
  float _KombiWetness;   // 0 dry - 1 soaked, set by KombiWeatherController
  struct Input {float3 worldPos;};

  float vhash(float2 p){return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453);}
  float vnoise(float2 p){float2 i=floor(p),f=frac(p);f=f*f*(3-2*f);
   return lerp(lerp(vhash(i),vhash(i+float2(1,0)),f.x),lerp(vhash(i+float2(0,1)),vhash(i+float2(1,1)),f.x),f.y);}
  // Cell borders (F2 - F1) for the crazed "crocodile" cracking that surrounds real potholes.
  float cells(float2 p){float2 i=floor(p),f=frac(p);float d1=8,d2=8;
   for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++){float2 g=float2(x,y);float2 o=float2(vhash(i+g),vhash(i+g+17.31));float d=length(g+o-f);
    if(d<d1){d2=d1;d1=d;}else if(d<d2)d2=d;}
   return d2-d1;}

  void surf(Input IN,inout SurfaceOutputStandard o) {
   float2 uv=IN.worldPos.xz/max(1,_MetresPerTile);
   fixed3 a=tex2D(_MainTex,uv).rgb;
   float grey=dot(a,float3(.2126,.7152,.0722));
   a=lerp(grey.xxx,a,.08)*.7;
   float patch=step(.94,frac(sin(dot(floor(IN.worldPos.xz/3),float2(12.9898,78.233)))*43758.5453));
   float3 asphalt=a*_Color.rgb*lerp(1,.72,patch);
   float3 albedo=asphalt;
   float3 normal=UnpackNormal(tex2D(_BumpMap,uv));
   float smoothness=1-tex2D(_RoughnessMap,uv).r;
   float occlusion=tex2D(_OcclusionMap,uv).r;

   // Potholes: a ragged, irregular hole in the surface course. Inside is broken binder and exposed,
   // dusty base gravel (not a dark pit), shadowed only under the broken edge; a thin crumbling lip marks
   // the edge, crocodile cracking spreads around it, and deep holes may hold a little muddy water.
   float hole=0,wall=0,lip=0,crackZone=0,water=0;
   int count=(int)_KombiPotholeCount;
   [loop] for(int i=0;i<MAX_POTHOLES;i++)
   {
    if(i>=count)break;
    float4 p=_KombiPotholes[i];float2 d=IN.worldPos.xz-p.xz;float dist=length(d);
    if(dist>p.w*2.2)continue;
    float4 data=_KombiPotholeData[i];float s=data.y;float angle=atan2(d.y,d.x);
    float shape=lerp(.45,1,data.w);
    float edge=p.w*(1+shape*(.16*sin(3*angle+s)+.09*sin(5*angle+s*1.7)+.05*sin(11*angle+s*2.3))+.14*(vnoise(IN.worldPos.xz*5.5+s)-.5));
    float r=dist/edge;
    hole=max(hole,1-smoothstep(.97,1.0,r));
    wall=max(wall,smoothstep(.62,.97,r)*(1-smoothstep(.97,1.0,r)));
    lip=max(lip,1-smoothstep(0,.035,abs(r-.985)));
    crackZone=max(crackZone,(1-smoothstep(1.0,1.9,r))*step(.98,r));
    if(data.z>.5)water=max(water,(1-smoothstep(.3,.46,r+.12*(vnoise(IN.worldPos.xz*3+s)-.5)))*.85);
   }
   if(crackZone>0)
   {
    float crack=1-smoothstep(.015,.055,cells(IN.worldPos.xz*4.2));
    crack*=crackZone*step(.35,vnoise(IN.worldPos.xz*1.7));
    albedo=lerp(albedo,albedo*.42,crack);
   }
   if(hole>0)
   {
    float gravel=vnoise(IN.worldPos.xz*30),chips=vnoise(IN.worldPos.xz*70);
    float3 base=lerp(float3(.24,.22,.19),float3(.36,.33,.29),gravel);
    base=lerp(base,float3(.46,.43,.38),step(.78,chips))*lerp(1,.7,step(chips,.18));
    float3 binder=asphalt*.82;
    float3 inside=lerp(binder,base,smoothstep(.25,.7,vnoise(IN.worldPos.xz*6.5)));
    inside*=lerp(1,.5,wall);                      // shadow under the broken edge
    albedo=lerp(albedo,inside,hole);
    normal=normalize(lerp(normal,normalize(float3((gravel-.5)*1.2,(chips-.5)*1.2,1)),hole));
    smoothness=lerp(smoothness,.12,hole);occlusion=lerp(occlusion,occlusion*lerp(1,.6,wall),hole);
   }
   albedo=lerp(albedo,albedo*.45,lip);
   // Rain: darker, glossy asphalt, and potholes fill with muddy water.
   float wet=saturate(_KombiWetness);
   water=max(water,hole*(1-wall)*smoothstep(.35,.9,wet)*.8);
   albedo*=lerp(1,.6,wet*(1-hole));smoothness=lerp(smoothness,.8,wet*(1-hole));
   albedo=lerp(albedo,lerp(albedo,float3(.2,.16,.11),.7),water);normal=lerp(normal,float3(0,0,1),water);smoothness=lerp(smoothness,.86,water);

   o.Albedo=albedo;o.Normal=normal;o.Metallic=0;o.Smoothness=smoothness;o.Occlusion=occlusion;
  }
  ENDCG
 }
 FallBack "Standard"
}
