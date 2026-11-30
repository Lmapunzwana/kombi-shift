Shader "Kombi Shift/Road Marking"
{
 // Road paint drawn just in front of the asphalt (depth offset) so it never flickers or sinks into the
 // road, with sun-faded, worn edges, and broken away wherever a pothole has taken the surface.
 Properties {
  _Color("Paint",Color)=(1,.78,.08,1)
  _Wear("Wear",Range(0,1))=.35
 }
 SubShader {
  Tags {"RenderType"="Opaque" "Queue"="Geometry+10" "ForceNoShadowCasting"="True"}
  Offset -2,-2
  CGPROGRAM
  #pragma surface surf Standard noshadow
  #pragma target 3.0
  fixed4 _Color;half _Wear;
  #define MAX_POTHOLES 48
  float4 _KombiPotholes[MAX_POTHOLES];
  float4 _KombiPotholeData[MAX_POTHOLES];
  float _KombiPotholeCount;
  float _KombiWetness;
  struct Input {float3 worldPos;};
  float vhash(float2 p){return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453);}
  float vnoise(float2 p){float2 i=floor(p),f=frac(p);f=f*f*(3-2*f);
   return lerp(lerp(vhash(i),vhash(i+float2(1,0)),f.x),lerp(vhash(i+float2(0,1)),vhash(i+float2(1,1)),f.x),f.y);}
  void surf(Input IN,inout SurfaceOutputStandard o){
   int count=(int)_KombiPotholeCount;
   [loop] for(int i=0;i<MAX_POTHOLES;i++)
   {
    if(i>=count)break;
    float4 p=_KombiPotholes[i];float2 d=IN.worldPos.xz-p.xz;float dist=length(d);
    if(dist>p.w*1.6)continue;
    // Same ragged outline as CityAsphalt.shader, so paint breaks exactly at the hole edge.
    float s=_KombiPotholeData[i].y;float angle=atan2(d.y,d.x);
    float edge=p.w*(1+lerp(.45,1,_KombiPotholeData[i].w)*(.16*sin(3*angle+s)+.09*sin(5*angle+s*1.7)+.05*sin(11*angle+s*2.3))+.14*(vnoise(IN.worldPos.xz*5.5+s)-.5));
    clip(dist-edge*1.06);
   }
   float wear=vnoise(IN.worldPos.xz*4.5)*.6+vnoise(IN.worldPos.xz*19)*.4;
   clip(wear-_Wear*.55);
   float faded=lerp(.72,1,vnoise(IN.worldPos.xz*1.3));
   o.Albedo=_Color.rgb*faded;o.Metallic=0;o.Smoothness=.25;o.Alpha=1;
  }
  ENDCG
 }
 FallBack "Diffuse"
}
