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

// The figures from the paint, three pixels for each one: 0 is the direction in the sky and the turn,
// 1 is the color and the age, 2 is the figure, its random number, the whole life and the radius.
// The first pixel of the last row counts them. The same size is in SkyFluidSetup
#define DROPS 4096
#define DROPS_SIZE uint2(48,257)

float4 DropUV(uint id,uint part)
{
	uint2 pixel = uint2(id%16*3+part,id/16);
	return float4((pixel+0.5)/DROPS_SIZE,0,0);
}

static const float4 DROP_COUNTER = float4(0.5/48,256.5/257,0,0);

#endif
