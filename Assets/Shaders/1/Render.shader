Shader "Graffiti/Render"
{
	Properties
	{
		_Steps ("Max steps per piece", Range(1, 24)) = 24
		_Flow ("Paint per tick", Float) = 4.5
		_Gap ("Distance between steps, in spot radii", Range(0.1, 1)) = 0.35
		_Noise ("Noise over the gradient", Range(0, 1)) = 1
		_NoiseTex ("Blue noise 128x128", 2D) = "gray" {}
		_TrafPrev ("Stencil shots of the last frame", 2DArray) = "" {}
		_TrafTex0 ("TrafTex 0", 2D) = "white" {}
		_TrafTex1 ("TrafTex 1", 2D) = "white" {}
		_TrafTex2 ("TrafTex 2", 2D) = "white" {}
		_TrafTex3 ("TrafTex 3", 2D) = "white" {}
		_TrafTex4 ("TrafTex 4", 2D) = "white" {}
		_TrafTex5 ("TrafTex 5", 2D) = "white" {}
		_TrafTex6 ("TrafTex 6", 2D) = "white" {}
		_TrafTex7 ("TrafTex 7", 2D) = "white" {}
	}

	CGINCLUDE
	#pragma require 2darray
	#define STENCIL_HISTORY
	#include "SprayZone.cginc"

	// Every slot is a piece of some stroke, from the point 1 to the point 2. 0 and 3 are their neighbours.
	// w of the points is the trigger
	float4 _P0[8];
	float4 _P1[8];
	float4 _P2[8];
	float4 _P3[8];
	// xy are the angles, z are the durations of 0-1, 1-2, 2-3 in ticks, 0 if there is no such neighbour,
	// w are the reach of the spray, the grain, the tick and the stencil shot
	float4 _R0[8];
	float4 _R1[8];
	float4 _R2[8];
	float4 _R3[8];
	// w is the part of the piece that is painted
	float4 _C[8];
	// the camera of the stencil shot
	float4 _ShotPos[8];
	float4 _ShotRot[8];
	float _Flow;
	float _Steps;
	float _Gap;
	float _Noise;
	Texture2D _NoiseTex;

	struct v2f
	{
		float4 pos : SV_POSITION;
		float3 dif : TEXCOORD0;
		float3 stencil : TEXCOORD1;
		nointerpolation float4 color : TEXCOORD2;
		nointerpolation float4 data : TEXCOORD3;// id, grain, random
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
	uint StepCount(float3 posA,float2 rotA,float3 posB,float2 rotB,float dist)
	{
		float4 a = Hit(posA,rotA,dist);
		float4 b = Hit(posB,rotB,dist);
		float n = distance(a.xyz,b.xyz)/(max(min(a.w,b.w),0.005)*_Gap);
		// Trembling of a hand that holds the spray still must not split the paint:
		// weak steps are lost in the rounding. So small moves are pressed down, big ones stay
		return clamp(ceil(n*n/(n+1.5)),1,round(_Steps));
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
		float4 color = _C[id];
		float3 time = float3(_R0[id].z,_R1[id].z,_R2[id].z);
		float dist = _R0[id].w;
		float grain = _R1[id].w;
		float tick = _R2[id].w;

		o.pos = UnityObjectToClipPos(float4(0,0,0,1));
		if(color.a<=0) return o;
		if(onlyNeon && (preview || max(color.r,max(color.g,color.b))<=1)) return o;

		// grains are not smeared: three handfuls per tick, each one with full power
		uint steps = grain!=0?3:StepCount(_P1[id].xyz,_R1[id].xy,_P2[id].xyz,_R2[id].xy,dist);
		if(stepId>=steps) return o;
		float t = (stepId+0.5)/steps;
		if(grain==0) t *= color.a;
		else
		{
			t /= time.y;
			if(t>color.a) return o;
		}

		float3 pos = Curve(_P0[id].xyz,_P1[id].xyz,_P2[id].xyz,_P3[id].xyz,time,t,dist);
		float2 origin = _R1[id].xy;
		float3 rot = Curve(Unwrap(_R0[id].xy,origin),float3(origin,0),Unwrap(_R2[id].xy,origin),Unwrap(_R3[id].xy,origin),time,t,2);
		float power = lerp(_P1[id].w,_P2[id].w,t);
		power *= power;

		// everything random comes from the tick, so it is the same for all the players
		float seed = tick*3+stepId;
		if(grain!=0) rot.z = frac(seed*0.8191725)*6.2831853;

		float3 ver = v.vertex.xyz;
		if(!ProjectZone(ver,pos,rot.xy,dist)) return o;
		// the canvas cuts the paint at its border by itself, the wall does not
		if(preview) ver.xy = clamp(ver.xy,float2(-8,0),float2(8,9));

		o.pos = UnityObjectToClipPos(float4(ver,1));
		// 16 meters are 7680 pixels
		o.texel = (ver.xy+float2(8,0))*480;
		o.dif = ToCone(ver,pos,rot,dist);
		// one shadow for all the steps
		o.stencil = ToShot(ver,_ShotPos[id].xyz,_ShotRot[id]);
		o.color = float4(color.rgb,power*(grain==0?_Flow*(preview?8:1)*color.a*time.y/steps:_Flow/3));
		o.data = grain==0
			?float4(_R3[id].w,0,0,float(stepId)/steps+frac(tick*0.6180340))
			:float4(_R3[id].w,grain,frac(seed*float2(0.7548777,0.5698403)));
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

			float Rand(int2 p)
			{
				uint n = asuint(p.x)*1973u+asuint(p.y)*9277u+26699u;
				n = (n<<13u)^n;
				return (float)((n*(n*n*15731u+789221u)+1376312589u)&0x7fffffffu)/2147483648.0;
			}

			// Snaps a point to the center of its grain
			float3 Snap(float3 dif,float2 rand,float s)
			{
				dif *= s;
				dif.xy -= (dif.xy+2048+rand)%1-0.5;
				dif.z -= (dif.z+Rand(dif.xy+rand.yx*100))%1-0.5;
				return dif/s;
			}

			float Spray(v2f i)
			{
				float3 dif = i.dif;
				uint id = i.data.x+0.01;
				float type = i.data.y;
				float2 rand = i.data.zw;
				float power = i.color.a;

				if(type==0) return Density(dif,i.stencil,id)*power;

				if(type>0)
				{
					float s = 40/type;
					float3 grain = Snap(dif,rand,s);
					float3 r = (grain-dif)*s*2;
					float d = dot(r,r);
					if(d>=1) return 0;
					return (Density(grain,i.stencil,id)*power>Rand(grain.xy*grain.z*100))*(1-d);
				}

				float s = -10/type;
				float3 grain = Snap(dif,rand,s);
				float3 r = dif+(dif<=grain?0.5:-0.5)/s;
				r = (grain-r)*s*2;
				r *= r;
				r *= r;
				float star = r.x+r.y+r.z;
				if(star<=2) return 0;
				return (Density(grain,i.stencil,id)*power*(2-grain.z)>Rand(grain.xy*grain.z*100))*min((star-2)*3,1);
			}

			float4 frag(v2f i) : SV_Target
			{
				float s = Spray(i);
				if(s<=0) discard;
				if(i.data.y==0)
				{
					// the result does not depend on the number of steps
					s = 1-exp(-s);
					// The gradient stays solid, the noise only makes this step a bit stronger or weaker,
					// just enough to hide the rounding of a 16 bit canvas
					float noise = frac(_NoiseTex.Load(int3(uint2(max(i.texel,0))%128,0)).r+i.data.w);
					s = saturate(s+(noise*2-1)*min(s,_Noise/256));
				}
				else s = min(s,1);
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
