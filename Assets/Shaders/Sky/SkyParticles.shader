Shader "Graffiti/SkyParticles"
{
	Properties
	{
		[NoScaleOffset] _State ("Particles", 2D) = "black" {}
		[NoScaleOffset] _Sky ("Fluid", CUBE) = "black" {}
		_Size ("Smallest and biggest radius, rad", Vector) = (0.004,0.012,0,0)
		_Fade ("Time to appear and to vanish, s", Float) = 3
		_Own ("How much of the color is its own", Range(0,1)) = 0.6
		_Brightness ("Brightness", Float) = 0.5
		_Inside ("How solid it is inside of the edge", Range(0,1)) = 0.25
	}

	SubShader
	{
		// right after the skybox
		Tags { "Queue"="Transparent-400" "RenderType"="Transparent" "IgnoreProjector"="True" }
		Cull Off
		ZWrite Off
		Blend SrcAlpha OneMinusSrcAlpha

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

			sampler2D_float _State;
			samplerCUBE _Sky;
			float4 _Size;
			float _Fade,_Own,_Brightness,_Inside;

			// a vertex is one whole number: 2 bits for the corner, the rest is the number of the particle
			struct appdata
			{
				uint data : TEXCOORD0;
				UNITY_VERTEX_INPUT_INSTANCE_ID
			};

			struct v2f
			{
				float4 pos : SV_POSITION;
				// how far every side is, 0 on it and 1 in the opposite corner
				float3 sides : TEXCOORD0;
				nointerpolation float4 color : TEXCOORD1;
				UNITY_VERTEX_OUTPUT_STEREO
			};

			v2f vert(appdata v)
			{
				v2f o;
				UNITY_SETUP_INSTANCE_ID(v);
				UNITY_INITIALIZE_OUTPUT(v2f,o);
				UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

				uint corner = v.data&3;
				uint id = v.data>>2;
				float4 place = tex2Dlod(_State,StateUV(id,0));
				float4 life = tex2Dlod(_State,StateUV(id,1));
				float3 own = Random(uint3(id,0,3));

				float shown = saturate(life.x/_Fade)*saturate((life.y-life.x)/_Fade);
				shown = shown*shown*(3-2*shown);

				float3 n = place.xyz;
				float3 right = normalize(cross(n,abs(n.y)<0.9?float3(0,1,0):float3(1,0,0)));
				float3 up = cross(n,right);
				float s,c;
				sincos(place.w+corner*2.0943951,s,c);
				// there are more small ones than big ones
				float size = lerp(_Size.x,_Size.y,own.x*own.x)*(0.5+0.5*shown);
				float3 dir = n+(right*c+up*s)*size;

				// It is a part of the sky: only the turn of the camera matters, so both eyes see the same
				o.pos = mul(UNITY_MATRIX_P,float4(mul((float3x3)UNITY_MATRIX_V,dir),1));
			#if defined(UNITY_REVERSED_Z)
				o.pos.z = o.pos.w*1e-6;
			#else
				o.pos.z = o.pos.w*(1-1e-6);
			#endif

				o.sides = float3(corner==0,corner==1,corner==2);
				float3 hue = saturate(abs(frac(life.z+float3(0,2,1)/3)*6-3)-1);
				hue = lerp(1,hue,0.85);
				float3 sky = texCUBElod(_Sky,float4(n,0)).rgb;
				float light = max(sky.r,max(sky.g,sky.b));
				// always a bit brighter than the paint behind it
				float3 color = lerp(sky/max(light,0.001),hue,_Own)*(light*0.7+_Brightness);
				o.color = float4(color,shown);
				return o;
			}

			float4 frag(v2f i) : SV_Target
			{
				float side = min(i.sides.x,min(i.sides.y,i.sides.z));
				float edge = 1-smoothstep(0.04,0.04+max(fwidth(side)*1.5,0.02),side);
				return float4(i.color.rgb,i.color.a*lerp(_Inside,1,edge));
			}
			ENDCG
		}
	}
}
