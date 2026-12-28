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
		_DropRate ("Figures per second", Float) = 30
		_DropSpread ("How wide the figures are thrown, rad", Float) = 0.1
		_DropSize ("Smallest and biggest radius of a figure, rad", Vector) = (0.0167,0.0333,0,0)
		_DropLife ("Shortest and longest life of a figure, s", Vector) = (12,20,0,0)
		_DropCarry ("How much of the flow carries a figure", Float) = 0.5
		_ColA ("Sky A", Color) = (0.084,0.123,0.242,1)
		_ColB ("Sky B", Color) = (0.242,0.097,0.374,1)
		_ColC ("Sky C", Color) = (0.033,0.297,0.363,1)
	}

	CGINCLUDE
	#include "HLSLSupport.cginc"
	// a phone reads a usual sampler2D with a low precision, and the place of a figure needs all of it
	#define sampler2D sampler2D_float
	#include "UnityCustomRenderTexture.cginc"
	#include "SkyParticles.cginc"

	samplerCUBE _Vel;
	float _Ambient,_Calm,_Push,_Burst,_Radius,_PaintRadius,_Flow,_Fade;
	float _DropRate,_DropSpread,_DropCarry;
	float4 _DropSize,_DropLife;
	float4 _ColA,_ColB,_ColC;

	// те же массивы, что и у холста
	// w is 0 for the gradient, else the number of the figure from 1, plus 8 for its second mode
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

	float3 PaintColor(float3 c)
	{
		float3 p = c*c;
		return IsNeon(c) ? saturate(p-1)*1.6 : p*p;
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
					if(_Rot[k].w<0.5 && IsNeon(_Col[k].rgb)) p += w*_Burst;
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
					// the figures do not fill the sky, they only push it
					if(_Col[k].a<=0 || _Rot[k].w>0.5) continue;
					float w = Brush(n,Forward(_RotPrev[k].xy),Forward(_Rot[k].xy),_PaintRadius);
					w = 1-exp(-w*_Col[k].a*_Flow*dt);
					c = lerp(c,float4(PaintColor(_Col[k].rgb),IsNeon(_Col[k].rgb)),w);
				}
				return c;
			}
			ENDCG
		}

		Pass
		{
			Name "Figures"
			CGPROGRAM
			#pragma vertex CustomRenderTextureVertexShader
			#pragma fragment frag
			#pragma target 3.5

			float4 frag(v2f_customrendertexture i) : SV_Target
			{
				uint2 pixel = i.localTexcoord.xy*DROPS_SIZE;
				uint id = pixel.y*16+pixel.x/3;
				uint part = pixel.x%3;
				float dt = Dt();

				// how many figures all the sprays throw in this frame
				float counter = tex2Dlod(_SelfTexture2D,DROP_COUNTER).x;
				float ends[8];
				float sum = 0;
				int k;
				for(k=0;k<8;k++)
				{
					if(_Rot[k].w>0.5) sum += saturate(_Col[k].a*2)*_DropRate*dt;
					ends[k] = sum;
				}
				uint first = floor(counter);
				if(id>=DROPS) return part==0 ? fmod(counter+sum,DROPS) : 0;

				// the oldest ones become the new ones
				uint born = floor(counter+sum)-first;
				uint number = (id+DROPS-first)%DROPS;
				if(number<born)
				{
					float at = number+1-frac(counter);
					// the last one that paints, if the rounding has lost a bit
					int from = -1;
					for(k=7;k>=0;k--)
						if(_Rot[k].w>0.5 && _Col[k].a>0 && (from<0 || at<=ends[k])) from = k;

					uint3 seed = uint3(id,asuint(_Time.y),5);
					float3 a = Random(seed);
					float3 b = Random(seed+uint3(0,0,1));
					if(part==1) return float4(PaintColor(_Col[from].rgb)*(IsNeon(_Col[from].rgb)?-1:1),0);
					if(part==2) return float4(_Rot[from].w,floor(b.x*997),lerp(_DropLife.x,_DropLife.y,b.y),lerp(_DropSize.x,_DropSize.y,b.z));
					float3 n = normalize(lerp(Forward(_RotPrev[from].xy),Forward(_Rot[from].xy),a.x));
					float3 t1 = normalize(cross(n,abs(n.y)<0.9?float3(0,1,0):float3(1,0,0)));
					float3 t2 = cross(n,t1);
					float s,c;
					sincos(a.y*6.2831853,s,c);
					return float4(normalize(n+(t1*c+t2*s)*sqrt(a.z)*_DropSpread),a.x*6.2831853);
				}

				float4 state = tex2Dlod(_SelfTexture2D,DropUV(id,part));
				if(part==1) state.w += dt;
				if(part==0)
				{
					float3 v = texCUBElod(_Vel,float4(state.xyz,0)).xyz;
					float speed = length(v);
					float3 own = Random(uint3(id,0,6));
					state.xyz = normalize(state.xyz+v*_DropCarry*dt+float3(0,0,1e-6));
					state.w = fmod(state.w+(own.x<0.5?-1:1)*(0.5+own.y*0.5)*2*speed/(speed+0.5)*dt,6.2831853);
				}
				return state;
			}
			ENDCG
		}
	}
}
