Shader "Skybox/SkyFluid"
{
	Properties
	{
		_Sky ("Fluid", CUBE) = "black" {}
		_Brightness ("Brightness", Float) = 1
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
			// forced: a standalone headset does not get these variants by itself
			#pragma multi_compile _ UNITY_SINGLE_PASS_STEREO STEREO_INSTANCING_ON STEREO_MULTIVIEW_ON
			#include "UnityCG.cginc"

			samplerCUBE _Sky;
			float _Brightness;

			struct appdata
			{
				float4 vertex : POSITION;
				UNITY_VERTEX_INPUT_INSTANCE_ID
			};

			struct v2f
			{
				float4 pos : SV_POSITION;
				float3 dir : TEXCOORD0;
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
				return o;
			}

			float4 frag(v2f i) : SV_Target
			{
				float3 c = texCUBElod(_Sky,float4(normalize(i.dir),0)).rgb*_Brightness;
				// дизеринг, чтобы на тёмном градиенте не было лестницы
				float noise = frac(52.9829189*frac(dot(i.pos.xy,float2(0.06711056,0.00583715))));
				c = sqrt(max(c,0))+(noise-0.5)/255;
				return float4(c*c,1);
			}
			ENDCG
		}
	}
}
