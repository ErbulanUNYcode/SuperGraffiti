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

// Shots of the stencil cameras: 4x4 for the slots of the canvas and 4x4 for the hands of the player
sampler2D _Slots;
sampler2D _Hands;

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
// shot is the euler angles of the camera and a half of its view
float3 ToShot(float3 p,float3 cameraPos,float4 shot)
{
	float3 dif = p-cameraPos;
	dif.xz = Turn(dif.xz,-shot.y);
	dif.yz = Turn(dif.yz,shot.x);
	dif.xy = Turn(dif.xy,shot.z)*0.5/tan(shot.w);
	return dif;
}

// 0-15 are the slots, 16-31 are the hands
float Stencil(uint shot,float2 uv)
{
	// a half of a pixel from the neighbours
	uv = clamp(uv,0.5/512,1-0.5/512);
	[branch] if(shot<16) return tex2Dlod(_Slots,float4((uv+float2(shot%4,shot/4))/4,0,0)).a;
	shot -= 16;
	return tex2Dlod(_Hands,float4((uv+float2(shot%4,shot/4))/4,0,0)).a;
}

// Paint density at a point of the cone, 0 outside of it.
// stencil is the same point in the space of the stencil camera, see ToShot.
// softness is how much of the spot the edge takes, 1 is the usual spray
float Density(float3 dif,float3 stencil,uint shot,float softness)
{
	if(dif.z<=0 || dif.z+0.05<=abs(dif.x) || dif.z+0.05<=abs(dif.y)) return 0;
	float2 r = dif.xy/dif.z;
	float d = dot(r,r);
	if(d>=1) return 0;
	dif.xy *= 0.5;
	float l = dot(dif,dif);
	if(l>=1) return 0;
	return pow((1-l)*min((1-d)/softness,1),4)*(1-Stencil(shot,stencil.xy/max(stencil.z,0.001)+0.5));
}

#endif
