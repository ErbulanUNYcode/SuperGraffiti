Shader "Graffiti/SkyDrops"
{
	Properties
	{
		[NoScaleOffset] _State ("Figures of the paint", 2D) = "black" {}
		[NoScaleOffset] _Shapes ("Shapes", 2DArray) = "" {}
		_Grow ("Time to grow, s", Float) = 0.18
		_Fade ("Time to vanish, s", Float) = 7
		_Soft ("Soft edge, 1 is the full gradient", Range(0,1)) = 0.5
		_Glow ("How much neon adds its light", Range(0,1)) = 0.6
	}

	SubShader
	{
		// right after the triangles of the sky
		Tags { "Queue"="Transparent-399" "RenderType"="Transparent" "IgnoreProjector"="True" }
		Cull Off
		ZWrite Off
		Blend One OneMinusSrcAlpha

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 3.5
			// forced: a standalone headset does not get these variants by itself
			#pragma multi_compile _ UNITY_SINGLE_PASS_STEREO STEREO_INSTANCING_ON STEREO_MULTIVIEW_ON
			#include "UnityCG.cginc"
			#include "SkyParticles.cginc"
			#include "../Menu/DropShapes.cginc"

			sampler2D_float _State;
			float _Grow,_Fade,_Soft,_Glow;

			// a vertex is one whole number: 2 bits for the corner, the rest is the number of the figure
			struct appdata
			{
				uint data : TEXCOORD0;
				UNITY_VERTEX_INPUT_INSTANCE_ID
			};

			struct v2f
			{
				float4 pos : SV_POSITION;
				// the point of the figure, its radius is 1
				float2 uv : TEXCOORD0;
				nointerpolation float4 color : TEXCOORD1;
				// the layer, how much it covers
				nointerpolation float2 data : TEXCOORD2;
				UNITY_VERTEX_OUTPUT_STEREO
			};

			v2f vert(appdata v)
			{
				v2f o;
				UNITY_SETUP_INSTANCE_ID(v);
				UNITY_INITIALIZE_OUTPUT(v2f,o);
				UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
				o.pos = float4(2,2,2,1);

				uint corner = v.data&3;
				uint id = v.data>>2;
				float4 paint = tex2Dlod(_State,DropUV(id,1));
				float4 kind = tex2Dlod(_State,DropUV(id,2));
				if(paint.w>=kind.z) return o;
				float4 place = tex2Dlod(_State,DropUV(id,0));

				float mode = kind.x>8.5?1:0;
				float zone = round(kind.x)-mode*8-1;
				float3 own = Random(uint3(id,kind.y,7));

				// jumps out and then slowly melts away. The next one in its place must not cut it off
				float grow = 1-saturate(paint.w/_Grow);
				grow = 1-grow*grow*grow;
				float counter = tex2Dlod(_State,DROP_COUNTER).x;
				float left = fmod(id+DROPS*2-floor(counter),DROPS);
				float shown = smoothstep(0,1,saturate((kind.z-paint.w)/_Fade))*saturate(left/100);

				// a triangle around the circle
				float2 p = (corner==0?float2(0,2):corner==1?float2(1.7320508,-1):float2(-1.7320508,-1))*1.12;
				o.uv = p;
				float2x2 pose = DropPose(zone,mode,float2(place.w,own.x*6.2831853),0.15+0.85*abs(cos(place.w*1.5+own.y*6.2831853)));
				if(zone==0) pose = mul(Rotation(place.w),pose);
				p = mul(pose,p)*kind.w*grow;

				float3 n = place.xyz;
				float3 right = normalize(cross(abs(n.y)<0.98?float3(0,1,0):float3(1,0,0),n));
				float3 up = cross(n,right);
				float3 dir = n+right*p.x+up*p.y;

				// It is a part of the sky: only the turn of the camera matters, so both eyes see the same
				o.pos = mul(UNITY_MATRIX_P,float4(mul((float3x3)UNITY_MATRIX_V,dir),1));
			#if defined(UNITY_REVERSED_Z)
				o.pos.z = o.pos.w*1e-6;
			#else
				o.pos.z = o.pos.w*(1-1e-6);
			#endif

				// the color of neon is below 0
				bool neon = min(paint.r,min(paint.g,paint.b))<0;
				o.color = float4(abs(paint.rgb),shown);
				o.data = float2(Layer(zone,mode,kind.y,1),neon?1-_Glow:1);
				return o;
			}

			float4 frag(v2f i) : SV_Target
			{
				float s = Shape(i.uv,ddx(i.uv),ddy(i.uv),i.data.x,_Soft);
				// the sky is linear, without the square the eye sees almost a hard edge
				s *= s*i.color.a;
				// the corners of the triangle are out of the picture
				s *= saturate((1.08-length(i.uv))/0.06);
				return float4(i.color.rgb*s,s*i.data.y);
			}
			ENDCG
		}
	}
}
