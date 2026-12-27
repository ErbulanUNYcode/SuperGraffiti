#ifndef DROP_SHAPES_INCLUDED
#define DROP_SHAPES_INCLUDED

// All the figures of the drops. Every layer of the array has the same figure twice:
// red is the way from the edge (0.25) to the middle (1), green is the picture itself.
// 0 circle, 1 star, 2 round five-pointed, 3 sharp five-pointed, 4 star with small rays,
// 5-11 snowflakes from simple to complex, 12-21 spots, 22-31 groups of spots
UNITY_DECLARE_TEX2DARRAY(_Shapes);

#ifndef UNITY_SAMPLE_TEX2DARRAY_GRAD
#define UNITY_SAMPLE_TEX2DARRAY_GRAD(tex,coord,dx,dy) tex.SampleGrad(sampler##tex,coord,dx,dy)
#endif

// Less than 1 takes a sharper mip. The canvas does not move, so it does not shimmer there
#ifndef SHAPE_BLUR
#define SHAPE_BLUR 1
#endif

// The figure has radius 1. The edge always takes at least a pixel: small drops get it from the mips.
// dx and dy are the steps of p between the pixels
float Shape(float2 p,float2 dx,float2 dy,float layer,float softness)
{
	const float scale = 120.0/256;
	float2 value = UNITY_SAMPLE_TEX2DARRAY_GRAD(_Shapes,float3(p*scale+0.5,layer),dx*scale*SHAPE_BLUR,dy*scale*SHAPE_BLUR).rg;
	// a figure bigger than its texture gets a sharp edge back
	float2 texels = (abs(dx)+abs(dy))*scale*256;
	float zoom = max(1.4/max(max(texels.x,texels.y),0.01),1);
	float edge = saturate((value.g-0.5)*zoom+0.5);
	float inside = saturate((value.r-0.25)/0.75);
	return edge*(softness>0.01?saturate(inside/softness):1);
}

// The remainder of whole numbers. A plain fmod sometimes gives the divisor itself instead of 0
float Remainder(float number,float divisor)
{
	return floor(fmod(number+0.5,divisor));
}

// depth is 0..1, only a snowflake needs it: the last step is a mix without the simple ones
float Layer(float zone,float mode,float number,float depth)
{
	if(zone==0) return 0;
	if(zone==1) return 1;
	if(zone==2) return 2+mode;
	if(zone==3) return 4;
	if(zone==4)
	{
		float level = min(floor(depth*7+0.5),7);
		return level<7?5+level:7+Remainder(number*7+3,5);
	}
	return 12+mode*10+Remainder(number,10);
}

float2x2 Rotation(float angle)
{
	float s,c;
	sincos(angle,s,c);
	return float2x2(c,-s,s,c);
}

float2x2 DropPose(float zone,float mode,float2 angles,float tilt)
{
	float2x2 turn = Rotation(angles.x);
	if(zone==0) return mode>0.5?mul(Rotation(0.35),float2x2(1.9,0,0,0.75)):float2x2(1,0,0,1);
	if((zone==1 || zone==3) && mode>0.5) return float2x2(1,0,0,1);
	// a falling snowflake is seen from any side
	if(zone==4 && mode>0.5) return mul(mul(turn,float2x2(1,0,0,tilt)),Rotation(angles.y));
	// the spots are mirrored too, so nobody sees the repeats
	if(zone==5) return mul(turn,float2x2(angles.y>3.14159?1:-1,0,0,1));
	return turn;
}

float2x2 IconPose(float zone,float mode)
{
	if(zone==0 && mode>0.5) return mul(Rotation(0.35),float2x2(1.25,0,0,0.55));
	if((zone==1 || zone==3) && mode<0.5) return Rotation(0.7853982);
	if(zone==4 && mode>0.5) return mul(mul(Rotation(0.6),float2x2(1,0,0,0.45)),Rotation(0.3));
	return float2x2(1,0,0,1);
}

#endif
