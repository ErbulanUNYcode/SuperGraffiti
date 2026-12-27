Shader "CustomRenderTexture/CanvasSmall"
{
	Properties
	{
		_MainTex ("Canvas", 2D) = "white" {}
	}

	SubShader
	{
		Lighting Off
		Blend One Zero

		Pass
		{
			CGPROGRAM
			#include "UnityCustomRenderTexture.cginc"
			#pragma vertex CustomRenderTextureVertexShader
			#pragma fragment frag

			sampler2D _MainTex;

			float4 frag(v2f_customrendertexture i) : SV_Target
			{
				float2 cell = 1/float2(_CustomRenderTextureWidth,_CustomRenderTextureHeight);
				float3 c = 0;
				for(int x=0;x<4;x++)
				for(int y=0;y<4;y++)
					c += tex2Dlod(_MainTex,float4(i.localTexcoord.xy+(float2(x,y)-1.5)/4*cell,0,0)).rgb;
				return float4(c/16,1);
			}
			ENDCG
		}
	}
}
