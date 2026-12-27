#ifndef SPRAY_ZONE_INCLUDED
#define SPRAY_ZONE_INCLUDED

#include "UnityCG.cginc"

// All 8 zones live in one mesh, the spray index is stored in the vertex color
struct appdata
{
	float4 vertex : POSITION;
	float4 color : COLOR;
	UNITY_VERTEX_INPUT_INSTANCE_ID
};

float4 _Pos[8];
float4 _Rot[8];
float _Dist[8];

sampler2D _TrafTex0;
sampler2D _TrafTex1;
sampler2D _TrafTex2;
sampler2D _TrafTex3;
sampler2D _TrafTex4;
sampler2D _TrafTex5;
sampler2D _TrafTex6;
sampler2D _TrafTex7;

float2 Turn(float2 v,float angle)
{
	float s,c;
	sincos(angle,s,c);
	return float2(v.x*c+v.y*s,v.y*c-v.x*s);
}

// Projects the zone disc onto the canvas plane z=0, returns false if the spray can not reach it
bool ProjectZone(inout float3 ver,float3 pos,float2 rot,float dist)
{
	ver *= (dist+0.05)/2.08;
	if(pos.z>0 || pos.z<-length(ver)) return false;

	ver.yz = Turn(ver.yz,-rot.x);
	ver.xz = Turn(ver.xz,rot.y);
	ver += pos;

	if(ver.z>0)
	{
		ver = pos+(ver-pos)/(ver.z-pos.z)*(-pos.z);
	}
	else
	{
		float3 offset = ver-pos;
		float l = length(offset);
		offset.xy = normalize(offset.xy)*sqrt(max(l*l-pos.z*pos.z,0));
		ver = pos+offset;
	}
	ver.z = 0;
	return true;
}

// Canvas point in the space of the spray cone
float3 ToCone(float3 p,float3 pos,float3 rot,float dist)
{
	float3 dif = p-pos;
	dif.xz = Turn(dif.xz,-rot.y);
	dif.yz = Turn(dif.yz,rot.x);
	dif.z = (dif.z-0.07)/4;
	dif.xy = Turn(dif.xy,rot.z);
	return dif*2/dist;
}

// Canvas point in the space of the stencil camera, xy/z+0.5 is its place in the texture.
// The camera stands in the nozzle, but has its own rotation and view: shot is the euler angles and a half of the view
float3 ToShot(float3 p,float3 pos,float2 rot,float4 shot)
{
	float2 s,c;
	sincos(rot,s,c);
	float3 dif = p-pos-float3(c.x*s.y,-s.x,c.x*c.y)*0.07;
	dif.xz = Turn(dif.xz,-shot.y);
	dif.yz = Turn(dif.yz,shot.x);
	dif.xy = Turn(dif.xy,shot.z)*0.5/tan(shot.w);
	return dif;
}

#ifdef STENCIL_HISTORY
UNITY_DECLARE_TEX2DARRAY(_TrafPrev);
#endif

// 0-7 are the shots of the current frame, 8-15 are the ones of the previous frame
float Stencil(uint id,float2 uv)
{
#ifdef STENCIL_HISTORY
	[branch] if(id>=8) return UNITY_SAMPLE_TEX2DARRAY_LOD(_TrafPrev,float3(uv,id-8),0).a;
#endif
	float4 p = float4(uv,0,0);
	[branch] switch(id)
	{
		case 0: return tex2Dlod(_TrafTex0,p).a;
		case 1: return tex2Dlod(_TrafTex1,p).a;
		case 2: return tex2Dlod(_TrafTex2,p).a;
		case 3: return tex2Dlod(_TrafTex3,p).a;
		case 4: return tex2Dlod(_TrafTex4,p).a;
		case 5: return tex2Dlod(_TrafTex5,p).a;
		case 6: return tex2Dlod(_TrafTex6,p).a;
		default: return tex2Dlod(_TrafTex7,p).a;
	}
}

// Paint density at a point of the cone, 0 outside of it.
// stencil is the same point in the space of the stencil camera, see ToShot
float Density(float3 dif,float3 stencil,uint id)
{
	if(dif.z<=0 || dif.z+0.05<=abs(dif.x) || dif.z+0.05<=abs(dif.y)) return 0;
	float2 r = dif.xy/dif.z;
	float d = dot(r,r);
	if(d>=1) return 0;
	dif.xy *= 0.5;
	float l = dot(dif,dif);
	if(l>=1) return 0;
	return pow((1-l)*(1-d),4)*(1-Stencil(id,stencil.xy/max(stencil.z,0.001)+0.5));
}

#endif
