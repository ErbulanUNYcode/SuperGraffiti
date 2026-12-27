#ifndef CANVAS_MIRROR_INCLUDED
#define CANVAS_MIRROR_INCLUDED

// Small copy of the canvas with mips
sampler2D _Canvas;
float _Mirror;

// The wall: 16x9 meters, z = 0, x from -8, y from 20
float2 CanvasUV(float3 pos,float3 dir)
{
	float2 hit = pos.xy+dir.xy*(-pos.z/max(dir.z,0.001));
	// far misses are clamped to keep the derivatives sane
	return clamp(float2(hit.x/16+0.5,(hit.y-20)/9),-1,2);
}

// Draws the canvas over the reflection where the reflected ray hits the wall.
// k is the strength of the reflection
void MirrorCanvas(float3 pos,float3 dir,inout float3 env,inout float3 k)
{
	float2 uv = CanvasUV(pos,dir);
	float3 canvas = tex2D(_Canvas,uv).rgb;
	// antialiased border
	float2 edge = saturate((0.5-abs(uv-0.5))/max(fwidth(uv),1e-5)+0.5);
	float hit = dir.z>0.001 && pos.z<0?edge.x*edge.y:0;
	env = lerp(env,canvas,hit);
	k = lerp(k,max(k,_Mirror),hit);
}

#endif
