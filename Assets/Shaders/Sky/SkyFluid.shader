Shader "Skybox/SkyFluid"
{
	Properties
	{
		_Sky ("Fluid", CUBE) = "black" {}
		_Brightness ("Brightness", Float) = 1
		_Depth ("Depth, degrees per eye", Range(0,2)) = 0.6
	}

	SubShader
	{
		Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
		Cull Off
		ZWrite Off

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			// forced: without these variants a standalone headset gets no per-eye offset
			#pragma multi_compile _ UNITY_SINGLE_PASS_STEREO STEREO_INSTANCING_ON STEREO_MULTIVIEW_ON
			#include "UnityCG.cginc"

			samplerCUBE _Sky;
			float _Brightness,_Depth;

			struct appdata
			{
				float4 vertex : POSITION;
				UNITY_VERTEX_INPUT_INSTANCE_ID
			};

			struct v2f
			{
				float4 pos : SV_POSITION;
				float3 dir : TEXCOORD0;
				nointerpolation float3 offset : TEXCOORD1;
				UNITY_VERTEX_OUTPUT_STEREO
			};

			v2f vert(appdata v)
			{
				v2f o;
				UNITY_SETUP_INSTANCE_ID(v);
				UNITY_INITIALIZE_OUTPUT(v2f,o);
				UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
				o.pos = UnityObjectToClipPos(v.vertex);
				o.dir = v.vertex.xyz;

				o.offset = 0;
			#if defined(USING_STEREO_MATRICES)
				// единичный вектор от центра головы к своему глазу
				float3 eye = _WorldSpaceCameraPos-(unity_StereoWorldSpaceCameraPos[0]+unity_StereoWorldSpaceCameraPos[1])/2;
				o.offset = eye/max(length(eye),1e-5);
			#endif
				return o;
			}

			float4 frag(v2f i) : SV_Target
			{
				float3 dir = normalize(i.dir);
				// чем плотнее краска, тем дальше читаем в сторону своего глаза, и тем ближе она кажется
				float3 c = texCUBElod(_Sky,float4(dir,0)).rgb;
				float h = smoothstep(0.05,0.5,max(c.r,max(c.g,c.b)));
				dir += i.offset*h*radians(_Depth);
				c = texCUBElod(_Sky,float4(dir,0)).rgb*_Brightness;
				// дизеринг, чтобы на тёмном градиенте не было лестницы
				float noise = frac(52.9829189*frac(dot(i.pos.xy,float2(0.06711056,0.00583715))));
				c = sqrt(max(c,0))+(noise-0.5)/255;
				return float4(c*c,1);
			}
			ENDCG
		}
	}
}
