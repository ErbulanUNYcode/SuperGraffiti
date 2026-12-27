Shader "Graffiti/Render"
{
	Properties
	{
		_Steps ("Max steps per piece", Range(1, 12)) = 12
		_Flow ("Paint per tick", Float) = 4.5
		_Gap ("Distance between steps, in spot radii", Range(0.1, 1)) = 0.35
		_Noise ("Noise over the gradient", Range(0, 1)) = 1
		_NoiseTex ("Blue noise 128x128", 2D) = "gray" {}
		_Slots ("Stencil shots of the slots", 2D) = "black" {}
		_Hands ("Stencil shots of the hands", 2D) = "black" {}
		_Drops ("Paint of the drops", Range(0.001, 0.05)) = 0.01
		[NoScaleOffset] _Shapes ("Figures of the drops", 2DArray) = "" {}
	}

	CGINCLUDE
	#include "SprayZone.cginc"
	#define SHAPE_BLUR 0.55
	#include "../Menu/DropShapes.cginc"
	#define SLOTS 16

	// Every slot is a piece of some stroke, from the point 1 to the point 2. 0 and 3 are their neighbours.
	// w of the points is the trigger
	float4 _Point0[SLOTS];
	float4 _Point1[SLOTS];
	float4 _Point2[SLOTS];
	float4 _Point3[SLOTS];
	// xy are the angles, z are the durations of 0-1, 1-2, 2-3 in ticks, 0 if there is no such neighbour,
	// w are the reach of the spray, the width of the cone and the number of the point 2. z of the last one is the number of the spray
	float4 _Angle0[SLOTS];
	float4 _Angle1[SLOTS];
	float4 _Angle2[SLOTS];
	float4 _Angle3[SLOTS];
	// w is the part of the piece that is painted
	float4 _PieceColor[SLOTS];
	// the camera of the stencil shot, w is the number of the shot and a half of the view
	float4 _PieceShotPos[SLOTS];
	float4 _PieceShotRot[SLOTS];
	// The settings of the menu. x is the radius of a drop as a part of the reach, y makes a part of the drops smaller
	// if it is more than 0 and paler if it is less. z is the softness, for a snowflake it is the pattern.
	// w is 0 for the gradient, else the number of the figure from 1, plus 8 for its second mode
	float4 _PieceStyle[SLOTS];
	float _Flow;
	float _Steps;
	float _Gap;
	float _Noise;
	float _Drops;
	Texture2D _NoiseTex;

	struct v2f
	{
		float4 pos : SV_POSITION;
		float3 dif : TEXCOORD0;
		float3 stencil : TEXCOORD1;
		// a is the dose of the gradient or alpha of the drop
		nointerpolation float4 color : TEXCOORD2;
		// the stencil shot, the layer of the figure (-1 is the gradient), the softness, the noise
		nointerpolation float4 data : TEXCOORD3;
		float2 texel : TEXCOORD4;// pixel of the canvas
		UNITY_VERTEX_OUTPUT_STEREO
	};

	// The same mesh is drawn on the canvas and, 20 meters above it, on the visible wall
	bool IsPreview()
	{
		return unity_ObjectToWorld._m13>10;
	}

	float3 Limit(float3 m,float3 d)
	{
		return m*min(1,3*length(d)/max(length(m),1e-6));
	}

	// From p1 to p2, the durations are in time. Catmull-Rom between the neighbours, a parabola at the ends
	float3 Curve(float3 p0,float3 p1,float3 p2,float3 p3,float3 time,float t,float jump)
	{
		float3 d = p2-p1;
		if(length(d)>jump) return p2;
		float3 v = d/time.y;
		bool before = time.x>0 && length(p1-p0)<=jump;
		bool after = time.z>0 && length(p3-p2)<=jump;
		float3 m1 = d;
		float3 m2 = d;
		if(before) m1 = Limit(((p1-p0)/time.x*time.y+v*time.x)/(time.x+time.y)*time.y,d);
		if(after) m2 = Limit((v*time.z+(p3-p2)/time.z*time.y)/(time.y+time.z)*time.y,d);
		if(before && !after) m2 = Limit(2*d-m1,d);
		if(after && !before) m1 = Limit(2*d-m2,d);
		float t2 = t*t;
		float t3 = t2*t;
		return p1+d*(3*t2-2*t3)+m1*(t3-2*t2+t)+m2*(t3-t2);
	}

	float3 Unwrap(float2 angle,float2 origin)
	{
		float2 d = angle-origin;
		return float3(origin+d-6.2831853*round(d/6.2831853),0);
	}

	// Where the center of the cone hits the wall, w is the radius of the visible spot there
	float4 Hit(float3 pos,float2 rot,float dist)
	{
		float2 s,c;
		sincos(rot,s,c);
		float3 dir = float3(c.x*s.y,-s.x,c.x*c.y);
		float l = min(-pos.z/max(dir.z,0.001),dist*2+0.07);
		// The spot follows Density(): it grows with the cone and shrinks to a point at the end of the reach
		float z = saturate((l-0.07)*0.5/dist);
		float z2 = z*z;
		float radius = z*dist*0.5*sqrt((1-z2)/(1-0.75*z2));
		return float4(pos+dir*l,radius);
	}

	// A resting spray needs one strong step, a fast or a thin one needs many
	uint StepCount(float3 posA,float2 rotA,float3 posB,float2 rotB,float dist,float width,float softness)
	{
		float4 a = Hit(posA,rotA,dist);
		float4 b = Hit(posB,rotB,dist);
		// a sharp edge shows every step, so they stand closer
		float n = distance(a.xyz,b.xyz)/max(max(min(a.w,b.w)*width,0.005)*_Gap*min(softness*1.5,1),0.004);
		// Trembling of a hand that holds the spray still must not split the paint:
		// weak steps are lost in the rounding. So small moves are pressed down, big ones stay
		return clamp(ceil(n*n/(n+1.5)),1,round(_Steps));
	}

	// pcg3d: the same numbers on every video card
	uint3 Hash(uint3 v)
	{
		v = v*1664525u+1013904223u;
		v.x += v.y*v.z;
		v.y += v.z*v.x;
		v.z += v.x*v.y;
		v ^= v>>16u;
		v.x += v.y*v.z;
		v.y += v.z*v.x;
		v.z += v.x*v.y;
		return v;
	}

	// from 0 to 1
	float3 Random(uint3 v)
	{
		return float3(Hash(v)>>8u)/16777216.0;
	}

	#define PARTICLES 512
	// a pixel of the canvas in meters
	#define PIXEL (1.0/480)

	// How much paint every figure has, its radius is 1
	static const float AREA[32] = {3.15,0.67,1.69,1.13,0.8,0.95,1.39,1.29,0.99,1.23,1.13,1.22,1.75,1.9,2.01,1.92,
		1.34,2.05,1.79,1.63,1.83,1.46,0.78,0.72,0.62,0.59,1.03,0.91,0.62,0.77,0.72,0.91};

	// One drop flies from the nozzle to the wall and leaves a triangle around its figure there.
	// Everything random comes from the number of the drop and the number of the point, so all the players see the same drops.
	// shape is the point of the figure, z is where its edge ends. paint is the layer, the softness and alpha.
	// Returns false if this drop does not exist
	bool Drop(uint id,uint index,uint corner,out float3 ver,out float3 shape,out float3 paint)
	{
		float3 time = float3(_Angle0[id].z,_Angle1[id].z,_Angle2[id].z);
		float dist = _Angle0[id].w;
		float width = _Angle1[id].w;
		float4 style = _PieceStyle[id];
		float mode = style.w>8.5?1:0;
		float zone = round(style.w)-mode*8-1;
		ver = 0;
		shape = 0;
		paint = 0;

		uint3 seed = uint3(index,_Angle2[id].w,_Angle3[id].z);
		float3 random = Random(seed);
		float3 random2 = Random(seed+uint3(0,0,8));
		float3 random3 = Random(seed+uint3(0,0,16));

		// the moment of the flight
		float t = random.x;

		float layer = Layer(zone,mode,floor(random3.z*997),style.z);
		// the radius of the drop in meters
		float size = max(style.x*dist,PIXEL);
		// The longer the frame the more drops, the trigger opens only a part of them.
		// The amount of paint is the same for any figure and any size
		float smaller = saturate(style.y)*0.9;
		float area = AREA[(uint)(layer+0.5)]*size*size/(dist*dist)*(1-smaller+smaller*smaller/3);
		float count = min(_Flow*_Drops*width*width/area*time.y,PARTICLES);
		float power = lerp(_Point1[id].w,_Point2[id].w,t);
		if(index>=count*power*power) return false;

		// the direction in the cone, the closer to the center the denser: it is exactly the density of the gradient
		float r2 = 1-pow(1-random.y,0.2);
		float2 s,c;
		sincos(random.z*6.2831853,s.x,c.x);
		float3 dir = float3(float2(c.x,s.x)*sqrt(r2)*0.25*width,1);

		float2 origin = _Angle1[id].xy;
		float2 rot = Curve(Unwrap(_Angle0[id].xy,origin),float3(origin,0),Unwrap(_Angle2[id].xy,origin),Unwrap(_Angle3[id].xy,origin),time,t,2).xy;
		float3 pos = Curve(_Point0[id].xyz,_Point1[id].xyz,_Point2[id].xyz,_Point3[id].xyz,time,t,dist);
		sincos(rot,s,c);
		pos += float3(c.x*s.y,-s.x,c.x*c.y)*0.07;
		dir.yz = Turn(dir.yz,-rot.x);
		dir.xz = Turn(dir.xz,rot.y);
		if(pos.z>0 || dir.z<0.01) return false;

		// some drops do not reach a far wall
		float way = -pos.z/dir.z;
		float z = way*0.5/dist;
		float l = z*z*(1+r2*0.25);
		if(l>=1 || random2.x>pow(1-l,4)) return false;

		// A drop either flies past the stencil or stays on it as a whole, its center decides
		float3 center = float3(pos.xy+dir.xy*way,0);
		float3 shot = ToShot(center,_PieceShotPos[id].xyz,_PieceShotRot[id]);
		if(Stencil(_PieceShotPos[id].w+0.01,shot.xy/max(shot.z,0.001)+0.5)>0.5) return false;

		// some are smaller or paler, and a drop smaller than a pixel is just a paler pixel
		size *= 1-smaller*random3.x;
		paint = float3(layer,zone==4?0:style.z,1-0.92*saturate(-style.y)*random3.x);
		float seen = max(size,PIXEL*0.7);
		paint.z *= size*size/(seen*seen);
		size = seen;

		// the triangle around the circle, clockwise. The edge of the figure needs a bit more place
		shape.z = 1+PIXEL*1.5/size;
		float2 p = (corner==0?float2(0,2):corner==1?float2(1.7320508,-1):float2(-1.7320508,-1))*shape.z;
		shape.xy = p;
		float2x2 pose = float2x2(1,0,0,1);
		if(zone>0) pose = DropPose(zone,mode,random2.yz*6.2831853,0.12+0.88*random3.y);
		if(determinant(pose)<0)
		{
			// a mirrored triangle would be seen from the back, so the figure is mirrored inside of it
			pose = mul(pose,float2x2(-1,0,0,1));
			shape.x = -shape.x;
		}
		p = mul(pose,p);

		// a round drop that comes from the side is smeared along its way, up to 4 times
		if(zone==0 && mode>0.5)
		{
			float2 along = dir.xy/max(length(dir.xy),1e-5);
			float smear = min(length(dir)/dir.z,4);
			p += along*dot(p,along)*(smear-1);
		}

		ver = center+float3(p*size,0);
		return true;
	}

	v2f Zone(appdata v,bool onlyNeon)
	{
		v2f o;
		UNITY_SETUP_INSTANCE_ID(v);
		UNITY_INITIALIZE_OUTPUT(v2f,o);
		UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

		uint id = round(v.color.r*255);
		uint stepId = round(v.color.g*255);
		bool preview = IsPreview();
		float4 color = _PieceColor[id];
		float3 time = float3(_Angle0[id].z,_Angle1[id].z,_Angle2[id].z);
		float dist = _Angle0[id].w;
		float width = _Angle1[id].w;
		bool drops = _PieceStyle[id].w>0.5;
		float number = _Angle2[id].w;

		o.pos = UnityObjectToClipPos(float4(0,0,0,1));
		if(color.a<=0) return o;
		if(onlyNeon && (preview || max(color.r,max(color.g,color.b))<=1)) return o;

		// the drops are in the same mesh: x is the number, y is the corner
		if(v.color.b>0.5)
		{
			float3 place;
			float3 shape;
			float3 paint;
			if(!drops || !Drop(id,round(v.vertex.x),round(v.vertex.y),place,shape,paint)) return o;
			o.pos = UnityObjectToClipPos(float4(place,1));
			o.texel = (place.xy+float2(8,0))*480;
			o.dif = shape;
			o.color = float4(color.rgb,paint.z);
			o.data = float4(_PieceShotPos[id].w,paint.xy,0);
			return o;
		}
		if(drops) return o;

		uint steps = StepCount(_Point1[id].xyz,_Angle1[id].xy,_Point2[id].xyz,_Angle2[id].xy,dist,width,_PieceStyle[id].z);
		if(stepId>=steps) return o;
		float t = (stepId+0.5)/steps*color.a;

		float3 pos = Curve(_Point0[id].xyz,_Point1[id].xyz,_Point2[id].xyz,_Point3[id].xyz,time,t,dist);
		float2 origin = _Angle1[id].xy;
		float3 rot = Curve(Unwrap(_Angle0[id].xy,origin),float3(origin,0),Unwrap(_Angle2[id].xy,origin),Unwrap(_Angle3[id].xy,origin),time,t,2);
		float power = lerp(_Point1[id].w,_Point2[id].w,t);
		power *= power;

		float3 ver = v.vertex.xyz;
		ver.xy *= width;
		if(!ProjectZone(ver,pos,rot.xy,dist)) return o;
		// the canvas cuts the paint at its border by itself, the wall does not
		if(preview) ver.xy = clamp(ver.xy,float2(-8,0),float2(8,9));

		o.pos = UnityObjectToClipPos(float4(ver,1));
		// 16 meters are 7680 pixels
		o.texel = (ver.xy+float2(8,0))*480;
		o.dif = ToCone(ver,pos,rot,dist);
		o.dif.xy /= width;
		// one shadow for all the steps
		o.stencil = ToShot(ver,_PieceShotPos[id].xyz,_PieceShotRot[id]);
		o.color = float4(color.rgb,power*_Flow*color.a*time.y/steps);
		// the noise comes from the number of the point, so it is the same for all the players
		o.data = float4(_PieceShotPos[id].w,-1,_PieceStyle[id].z,float(stepId)/steps+frac(number*0.6180340));
		return o;
	}
	ENDCG

	SubShader
	{
		Tags
		{
			"RenderType"="Transparent"
			"Queue"="Overlay"
			"IgnoreProjector"="True"
		}

		ZWrite Off
		ZTest LEqual
		Offset -1,-1
		Cull Back

		// The canvas is never read here: that is what lets it live without MSAA
		Pass
		{
			Name "Paint"
			Blend SrcAlpha OneMinusSrcAlpha, Zero One

			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma multi_compile _ UNITY_SINGLE_PASS_STEREO STEREO_INSTANCING_ON STEREO_MULTIVIEW_ON

			v2f vert(appdata v)
			{
				return Zone(v,false);
			}

			float4 frag(v2f i) : SV_Target
			{
				uint shot = i.data.x+0.01;
				float s;
				float2 dx = ddx(i.dif.xy);
				float2 dy = ddy(i.dif.xy);
				float2 r = i.dif.xy/i.dif.z;
				// even the sharpest spot has an edge of a few pixels
				float edge = min(fwidth(dot(r,r))*3,1);
				if(i.data.y>-0.5)
				{
					// the canvas cuts the paint at its border by itself, the wall does not
					if(any(i.texel<0) || any(i.texel>float2(7680,4320))) discard;
					s = Shape(i.dif.xy,dx,dy,i.data.y,i.data.z)*i.color.a;
					// nothing outside of the figure: far mips are too rough there
					s *= saturate((i.dif.z-length(i.dif.xy))/(i.dif.z-1));
					if(s<=0) discard;
				}
				else
				{
					s = Density(i.dif,i.stencil,shot,max(i.data.z,edge))*i.color.a;
					if(s<=0) discard;
					// the result does not depend on the number of steps
					s = 1-exp(-s);
					// The gradient stays solid, the noise only makes this step a bit stronger or weaker,
					// just enough to hide the rounding of a 16 bit canvas
					float noise = frac(_NoiseTex.Load(int3(uint2(max(i.texel,0))%128,0)).r+i.data.w);
					s = saturate(s+(noise*2-1)*min(s,_Noise/256));
				}
				float3 c = i.color.rgb*i.color.rgb;
				return float4(c*c,s);
			}
			ENDCG
		}

		// Neon colors are above 1 and a float canvas does not clamp them by itself
		Pass
		{
			Name "Clamp neon"
			BlendOp Min
			Blend One One

			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma multi_compile _ UNITY_SINGLE_PASS_STEREO STEREO_INSTANCING_ON STEREO_MULTIVIEW_ON

			v2f vert(appdata v)
			{
				return Zone(v,true);
			}

			float4 frag(v2f i) : SV_Target
			{
				return 0.999;
			}
			ENDCG
		}
	}
}
