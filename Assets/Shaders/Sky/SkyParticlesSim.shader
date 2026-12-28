Shader "CustomRenderTexture/SkyParticlesSim"
{
	Properties
	{
		_Vel ("Velocity", CUBE) = "black" {}
		_Carry ("How much of the flow carries them", Float) = 0.5
		_Spin ("The fastest spin, rad/s", Float) = 2
		_Hue ("Drift of the hue, turns per second", Float) = 0.02
		_Life ("Shortest and longest life, s", Vector) = (12,30,0,0)
	}

	SubShader
	{
		Lighting Off
		Blend One Zero

		Pass
		{
			Name "Particles"
			CGPROGRAM
			#pragma vertex CustomRenderTextureVertexShader
			#pragma fragment frag
			#pragma target 3.5

			#include "HLSLSupport.cginc"
			// a phone reads a usual sampler2D with a low precision, and a place needs all of it
			#define sampler2D sampler2D_float
			#include "UnityCustomRenderTexture.cginc"
			#include "SkyParticles.cginc"

			samplerCUBE_float _Vel;
			float _Carry,_Spin,_Hue;
			float4 _Life;

			float4 frag(v2f_customrendertexture i) : SV_Target
			{
				uint2 pixel = i.localTexcoord.xy*STATE_SIZE;
				uint id = pixel.y*(STATE_SIZE.x/2)+pixel.x/2;
				float dt = clamp(unity_DeltaTime.x,0.002,0.033);

				float4 place = tex2Dlod(_SelfTexture2D,StateUV(id,0));
				float4 life = tex2Dlod(_SelfTexture2D,StateUV(id,1));

				// what never changes for a particle
				float3 own = Random(uint3(id,0,0));

				if(life.x>=life.y)
				{
					// a new life in a new place
					bool first = life.y<=0;
					uint3 seed = uint3(id,asuint(_Time.y),1);
					float3 a = Random(seed);
					float3 b = Random(seed+uint3(0,0,1));
					float s,c;
					sincos(a.x*6.2831853,s,c);
					float y = a.y*2-1;
					place = float4(float3(c,0,s)*sqrt(1-y*y)+float3(0,y,0),b.x*6.2831853);
					life.y = lerp(_Life.x,_Life.y,a.z);
					// at the start of the world they are of any age, or all of them would blink together
					life.x = first ? b.y*life.y : 0;
					life.z = b.z;
				}
				else
				{
					float3 v = texCUBElod(_Vel,float4(place.xyz,0)).xyz;
					float speed = length(v);
					place.xyz = normalize(place.xyz+v*_Carry*dt);
					// the faster the flow the faster the spin, but it never becomes a fan
					float side = own.x<0.5?-1:1;
					place.w = fmod(place.w+side*(0.5+own.y*0.5)*_Spin*speed/(speed+0.5)*dt,6.2831853);
					life.x += dt;
					life.z = frac(life.z+(own.z*2-1)*_Hue*dt+1);
				}
				return pixel.x&1 ? life : place;
			}
			ENDCG
		}
	}
}
