Shader "Graffiti/Mark"
{
	Properties
	{
		_TrafTex0 ("TrafTex 0", 2D) = "white" {}
		_TrafTex1 ("TrafTex 1", 2D) = "white" {}
		_TrafTex2 ("TrafTex 2", 2D) = "white" {}
		_TrafTex3 ("TrafTex 3", 2D) = "white" {}
		_TrafTex4 ("TrafTex 4", 2D) = "white" {}
		_TrafTex5 ("TrafTex 5", 2D) = "white" {}
		_TrafTex6 ("TrafTex 6", 2D) = "white" {}
		_TrafTex7 ("TrafTex 7", 2D) = "white" {}
	}

	SubShader
	{
		Tags
		{
			"RenderType"="Opaque"
			"Queue"="Overlay"
		}

		ZWrite Off
		ZTest Always
		Cull Back
		Blend One Zero

		// One mesh for all sprays, so every old mark is erased before any new one is drawn
		Pass
		{
			Name "Erase"
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#include "SprayZone.cginc"

			float4 _PrevPos[8];
			float4 _PrevRot[8];
			float _PrevDist[8];
			int _PrevR;
			int _PrevL;

			float4 vert(appdata v) : SV_POSITION
			{
				int id = round(v.color.r*255);
				float3 ver = v.vertex.xyz;
				if((id!=_PrevR && id!=_PrevL) || !ProjectZone(ver,_PrevPos[id].xyz,_PrevRot[id].xy,_PrevDist[id])) ver = 0;
				return UnityObjectToClipPos(float4(ver,1));
			}

			float4 frag() : SV_Target
			{
				return 0;
			}
			ENDCG
		}

		Pass
		{
			Name "Mark"
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#include "SprayZone.cginc"

			int _CurrentR;
			int _CurrentL;
			float4 _ShotPos[8];
			float4 _ShotRot[8];

			struct v2f
			{
				float4 pos : SV_POSITION;
				float3 dif : TEXCOORD0;
				float3 stencil : TEXCOORD1;
				nointerpolation uint id : TEXCOORD2;
			};

			v2f vert(appdata v)
			{
				v2f o;
				int id = round(v.color.r*255);
				float3 ver = v.vertex.xyz;
				if((id!=_CurrentR && id!=_CurrentL) || !ProjectZone(ver,_Pos[id].xyz,_Rot[id].xy,_Dist[id])) ver = 0;
				o.pos = UnityObjectToClipPos(float4(ver,1));
				o.dif = ToCone(ver,_Pos[id].xyz,_Rot[id].xyz,_Dist[id]);
				o.stencil = ToShot(ver,_ShotPos[id].xyz,_ShotRot[id]);
				o.id = id;
				return o;
			}

			float4 frag(v2f i) : SV_Target
			{
				clip(Density(i.dif,i.stencil,i.id)-0.001);
				return 1;
			}
			ENDCG
		}
	}
}
