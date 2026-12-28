#ifndef SKY_PARTICLES_INCLUDED
#define SKY_PARTICLES_INCLUDED

// Two pixels for a particle: xyz is the direction in the sky and w is the turn,
// then x is the age, y is the whole life, z is the hue. The same size is in SkyFluidSetup
#define STATE_SIZE uint2(64,32)

float4 StateUV(uint id,uint part)
{
	uint2 pixel = uint2(id%(STATE_SIZE.x/2)*2+part,id/(STATE_SIZE.x/2));
	return float4((pixel+0.5)/STATE_SIZE,0,0);
}

// from 0 to 1, pcg3d: the same numbers on every video card
float3 Random(uint3 v)
{
	v = v*1664525u+1013904223u;
	v.x += v.y*v.z;
	v.y += v.z*v.x;
	v.z += v.x*v.y;
	v ^= v>>16u;
	v.x += v.y*v.z;
	v.y += v.z*v.x;
	v.z += v.x*v.y;
	return float3(v>>8u)/16777216.0;
}

#endif
