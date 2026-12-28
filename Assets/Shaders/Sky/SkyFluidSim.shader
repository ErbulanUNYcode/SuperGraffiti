Shader "CustomRenderTexture/SkyFluidSim"
{
	Properties
	{
		_Vel ("Velocity", CUBE) = "black" {}
		_Ambient ("Ambient flow, rad/s", Float) = 0.084
		_Calm ("Flow calm down, 1/s", Float) = 0.25
		_Push ("Turn push", Float) = 0.45
		_Burst ("Neon burst", Float) = 0.004
		_Radius ("Push radius, rad", Float) = 0.075
		_PaintRadius ("Paint radius, rad", Float) = 0.0675
		_Flow ("Paint flow, 1/s", Float) = 48
		_Fade ("Paint fade, 1/s", Float) = 0.045
		_ColA ("Sky A", Color) = (0.084,0.123,0.242,1)
		_ColB ("Sky B", Color) = (0.242,0.097,0.374,1)
		_ColC ("Sky C", Color) = (0.033,0.297,0.363,1)
	}

	CGINCLUDE
	#include "UnityCustomRenderTexture.cginc"

	samplerCUBE _Vel;
	float _Ambient,_Calm,_Push,_Burst,_Radius,_PaintRadius,_Flow,_Fade;
	float4 _ColA,_ColB,_ColC;

	// те же массивы, что и у холста
	float4 _Rot[8];
	float4 _RotPrev[8];
	float4 _Col[8];

	float Dt()
	{
		return clamp(unity_DeltaTime.x,0.002,0.033);
	}

	// куда смотрит баллончик, углы в радианах
	float3 Forward(float2 rot)
	{
		return float3(sin(rot.y)*cos(rot.x),-sin(rot.x),cos(rot.y)*cos(rot.x));
	}

	// вес мазка: расстояние до отрезка между прошлым и текущим кадром
	float Brush(float3 n,float3 a,float3 b,float radius)
	{
		float3 ab = b-a;
		float t = saturate(dot(n-a,ab)/max(dot(ab,ab),1e-6));
		float3 d = n-(a+ab*t);
		return exp(-dot(d,d)/(radius*radius));
	}

	// у неона все каналы больше единицы, оттенок лежит в избытке
	bool IsNeon(float3 c)
	{
		return min(c.r,min(c.g,c.b))>=0.999 && max(c.r,max(c.g,c.b))>1.001;
	}

	static const float3 K[5] =
	{
		float3(1.7,0.6,-1.1),
		float3(-0.8,2.1,1.3),
		float3(2.6,-1.4,1.9),
		float3(-2.9,-1.2,2.2),
		float3(1.1,3.3,-2.4)
	};
	ENDCG

	SubShader
	{
		Lighting Off
		Blend One Zero

		Pass
		{
			Name "Velocity"
			CGPROGRAM
			#pragma vertex CustomRenderTextureVertexShader
			#pragma fragment frag
			#pragma target 3.0

			// xyz скорость по касательной, w давление
			float4 S(float3 d)
			{
				return texCUBElod(_SelfTextureCube,float4(d,0));
			}

			float4 frag(v2f_customrendertexture i) : SV_Target
			{
				float dt = Dt();
				float3 n = normalize(i.direction);
				float3 t1 = normalize(cross(n,abs(n.y)<0.9?float3(0,1,0):float3(1,0,0)));
				float3 t2 = cross(n,t1);
				float h = 1.5708/_CustomRenderTextureWidth;

				float4 c = S(n);
				float4 r = S(normalize(n+t1*h));
				float4 l = S(normalize(n-t1*h));
				float4 u = S(normalize(n+t2*h));
				float4 d = S(normalize(n-t2*h));

				float3 v = S(normalize(n-c.xyz*dt)).xyz;
				v = lerp(v,(r.xyz+l.xyz+u.xyz+d.xyz)/4,0.1);

				// один проход: давление продолжается с прошлого кадра
				const float a = 0.35;
				float div = dot(r.xyz-l.xyz,t1)+dot(u.xyz-d.xyz,t2);
				float p = lerp(c.w,(r.w+l.w+u.w+d.w)/4,0.5);
				p = (p-a*0.5*div)*0.995;
				v -= a*0.5*((r.w-l.w)*t1+(u.w-d.w)*t2);

				// собственный вихревой шум неба
				float3 g = 0;
				for(int j=0;j<5;j++) g += K[j]*cos(dot(K[j],n)*1.6+_Time.y*(0.06+0.024*j)+j*1.7);
				v = lerp(v,cross(n,g)*_Ambient*0.4,1-exp(-dt*_Calm));

				for(int k=0;k<8;k++)
				{
					if(_Col[k].a<=0) continue;
					float3 from = Forward(_RotPrev[k].xy);
					float3 to = Forward(_Rot[k].xy);
					// толкает только поворот баллончика
					float3 move = (to-from)/dt*_Push;
					move *= min(1,1.2/max(length(move),1e-4));
					float w = Brush(n,from,to,_Radius)*saturate(_Col[k].a*2);
					// the same push at any frame rate, a quarter of the way in a frame at 72
					v = lerp(v,move,w*(1-exp(-dt*20.7)));
					if(IsNeon(_Col[k].rgb)) p += w*_Burst;
				}

				v -= n*dot(v,n);
				v *= min(1,3/max(length(v),1e-4));
				return float4(v,clamp(p,-2,2));
			}
			ENDCG
		}

		Pass
		{
			Name "Color"
			CGPROGRAM
			#pragma vertex CustomRenderTextureVertexShader
			#pragma fragment frag
			#pragma target 3.0

			// a = сколько здесь неона, он тает медленнее
			float4 frag(v2f_customrendertexture i) : SV_Target
			{
				float dt = Dt();
				float3 n = normalize(i.direction);
				float3 v = texCUBElod(_Vel,float4(n,0)).xyz;
				float4 c = texCUBElod(_SelfTextureCube,float4(normalize(n-v*dt),0));

				float2 f = 0;
				for(int j=0;j<5;j++)
				{
					f.x += sin(dot(K[j],n)*1.3+_Time.y*0.048+j*2.1);
					f.y += sin(dot(K[j].zxy,n)*1.7-_Time.y*0.036+j*1.3);
				}
				f = smoothstep(-1.6,1.6,f);
				float3 sky = lerp(lerp(_ColA.rgb,_ColB.rgb,f.x),_ColC.rgb,f.y*0.6);
				c.rgb = lerp(c.rgb,sky,1-exp(-dt*_Fade/(1+c.a*2)));
				c.a *= exp(-dt*0.03);

				for(int k=0;k<8;k++)
				{
					if(_Col[k].a<=0) continue;
					float w = Brush(n,Forward(_RotPrev[k].xy),Forward(_Rot[k].xy),_PaintRadius);
					w = 1-exp(-w*_Col[k].a*_Flow*dt);
					bool neon = IsNeon(_Col[k].rgb);
					float3 p = _Col[k].rgb*_Col[k].rgb;
					p = neon ? saturate(p-1)*1.6 : p*p;
					c = lerp(c,float4(p,neon),w);
				}
				return c;
			}
			ENDCG
		}
	}
}
