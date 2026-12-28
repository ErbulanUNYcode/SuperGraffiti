// The menu of the drops. Udon gives only the cursor and the settings, all the picture is made here.
// One unit is the radius of the panel. The mesh is made by Tools/Graffiti/Setup drops menu
Shader "Graffiti/SprayMenu"
{
	Properties
	{
		[NoScaleOffset] _Shapes("Shapes", 2DArray) = "" {}
		_Size("Radius of the panel, part of the eye height", Range(0.08,0.3)) = 0.15
		_RowLength("Length of the row, panel radiuses", Range(0.2,2)) = 1.2
		_RowCount("Samples in the row", Range(3,8)) = 6
		_RowSize("Size of a sample", Range(0.03,0.2)) = 0.055
		_RowFront("Alpha of the samples in front of the panel", Range(0,1)) = 0.3
		_RowBack("Alpha of the samples behind the panel", Range(0,1)) = 0.75
		_Dark("Darkness of the panel", Range(0,1)) = 0.15
		_Lines("Color of the lines", Color) = (1,1,1,0.8)
		_Accent("Color of the center", Color) = (0.5,0.47,0.87,1)
		[HideInInspector] _Color("Color of the paint", Color) = (1,1,1,1)
		// x, y, the zone (-1 is the center), the trigger
		[HideInInspector] _Cursor("Cursor", Vector) = (0,0,-1,0)
		// the radius of a drop, the angle in the zone -1..1, the softness, the modes as bits
		[HideInInspector] _Brush("Brush", Vector) = (0.1,0,1,0)
		// the width of the cone 0..1, its length in meters, the place of the hand
		[HideInInspector] _Cone("Cone", Vector) = (0.6,1,0,0)
		[HideInInspector] _Nozzle("Nozzle", Vector) = (0,0,0,0)
		[HideInInspector] _NozzleDir("Nozzle direction", Vector) = (0,0,1,0)
	}
	SubShader
	{
		Tags { "Queue"="Transparent+100" "RenderType"="Transparent" "IgnoreProjector"="True" }
		Blend SrcAlpha OneMinusSrcAlpha
		ZWrite Off
		Cull Off

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 3.5
			#include "UnityCG.cginc"
			#include "DropShapes.cginc"

			// the same numbers are in Spray.cs
			#define HUB 0.305
			#define RING 0.39
			#define GAP 0.05
			#define STABLE 4
			// the last angle at the far end of a zone, it is less near the center
			#define LAST 24.6
			#define RAD 0.01745329

			float _RowLength,_RowCount,_RowSize,_RowFront,_RowBack,_Dark;
			float4 _Lines,_Accent,_Color,_Cursor,_Brush,_Cone,_Nozzle,_NozzleDir;

			struct appdata
			{
				float4 vertex : POSITION;
				float2 corner : TEXCOORD0;
				// the kind of the figure, its number, two random numbers
				float4 data : TEXCOORD1;
				// two random angles
				float2 angles : TEXCOORD2;
				UNITY_VERTEX_INPUT_INSTANCE_ID
			};

			struct v2f
			{
				float4 pos : SV_POSITION;
				float2 uv : TEXCOORD0;
				// the place on the panel
				float2 panel : TEXCOORD1;
				// the kind, the layer, the softness, alpha
				nointerpolation float4 data : TEXCOORD2;
				UNITY_VERTEX_OUTPUT_STEREO
			};

			// clockwise from the top
			float2 Around(float degrees)
			{
				float2 r;
				sincos(degrees*RAD,r.x,r.y);
				return r;
			}

			float Mode(float zone)
			{
				return Remainder(floor(_Brush.w/exp2(zone)+0.001),2);
			}

			// the radius of the snail line, t is a part of the full turn
			float Snail(float t)
			{
				return 0.053+0.23*t;
			}

			float3 Head()
			{
				#if defined(USING_STEREO_MATRICES)
				return (unity_StereoWorldSpaceCameraPos[0]+unity_StereoWorldSpaceCameraPos[1])*0.5;
				#else
				return _WorldSpaceCameraPos;
				#endif
			}

			v2f vert(appdata v)
			{
				v2f o;
				UNITY_SETUP_INSTANCE_ID(v);
				UNITY_INITIALIZE_OUTPUT(v2f,o);
				UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
				o.pos = float4(2,2,2,1);

				float kind = round(v.data.x);
				float index = round(v.data.y);
				float zone = round(_Cursor.z);
				float angle = _Brush.y;
				float softness = _Brush.z;

				if(kind==0)
				{
					o.panel = v.corner*1.4;
					o.pos = UnityObjectToClipPos(float4(o.panel,0,1));
					return o;
				}

				if(kind==7)
				{
					// the stable place in the middle of the zone
					if(zone<0) return o;
					o.panel = v.corner;
					o.pos = UnityObjectToClipPos(float4(o.panel,0,1));
					o.data = float4(7,0,0,1);
					return o;
				}

				if(kind==6)
				{
					// The cursor is over everything. The square covers the ring and the dot
					o.panel = (_Cursor.xy+_Cone.zw)*0.5+v.corner*(abs(_Cursor.xy-_Cone.zw)*0.5+0.06);
					o.pos = UnityObjectToClipPos(float4(o.panel,0,1));
					o.data = float4(6,0,0,1);
					return o;
				}

				if(kind==5)
				{
					if(zone>=0) return o;
					float3 dir = _NozzleDir.xyz;
					float3 right = normalize(cross(abs(dir.y)<0.9?float3(0,1,0):float3(1,0,0),dir));
					float3 up = cross(dir,right);
					float width = 0.25*(0.25+1.25*_Cone.x);
					float2 side = Around(v.vertex.y*360)*width;
					float3 place = _Nozzle.xyz+(dir+right*side.x+up*side.y)*v.vertex.x*_Cone.y;
					o.pos = mul(UNITY_MATRIX_VP,float4(place,1));
					o.uv = v.vertex.xx;
					o.data = float4(5,0,0,1);
					return o;
				}

				float2 shape = v.corner*1.12;

				if(kind==4)
				{
					// the row goes through the center, the far one is the sharpest
					float count = round(_RowCount);
					float number = floor(index/3+0.01);
					float part = index-number*3;
					if(zone<0 || number>=count) return o;
					float t = number/(count-1);
					float now = 1-softness;
					bool front = t<=now+0.001;
					if(front!=(v.data.z>0.5)) return o;
					float near = saturate(1-abs(t-now)*(count-1));
					float size = _RowSize*(1+near);
					float mine = 1-t;
					float layer = Layer(zone,Mode(zone),3,mine);
					float2 offset = 0;
					bool mix = zone==4 && mine>0.99;
					if(mix)
					{
						layer = 7+part*2;
						offset = Around(part*120+60)*size*0.85;
						size *= 0.75;
					}
					else if(part>0) return o;

					// always turned to the head
					float3 center = mul(unity_ObjectToWorld,float4(0,0,(t-now)*_RowLength,1)).xyz;
					float scale = length(unity_ObjectToWorld._m00_m10_m20);
					float3 forward = normalize(center-Head());
					float3 right = normalize(cross(float3(0,1,0),forward));
					float3 up = cross(forward,right);
					float2 local = (offset+shape*size)*scale;
					o.pos = mul(UNITY_MATRIX_VP,float4(center+right*local.x+up*local.y,1));
					o.uv = shape;
					o.data = float4(4,layer,zone==4?0:mine,lerp(front?_RowFront:_RowBack,1,near));
					return o;
				}

				float2 place;
				float size,alpha = 1,number = 3,own = kind==1?index:zone,soft = softness;
				float mode = Mode(own);
				float2x2 pose = float2x2(1,0,0,1);
				if(kind==1)
				{
					// One figure for every other zone. They all follow the depth, so a figure can be found by eye
					if(index==zone) return o;
					place = Around(index*60+30)*0.68;
					size = 0.17;
					pose = IconPose(own,mode);
				}
				else if(kind==2)
				{
					if(zone<0) return o;
					size = _Brush.x;
					if(index>=clamp(0.0737/(size*size),6,220)) return o;
					place = Around(zone*60+30+v.vertex.y)*v.vertex.x;
					size *= 1-0.9*saturate(angle)*v.data.z;
					alpha = 1-0.92*saturate(-angle)*v.data.z;
					number = index;
					pose = DropPose(own,mode,v.angles,v.data.w);
				}
				else
				{
					// around the zone: what a click does, smaller ones clockwise and paler ones counterclockwise
					if(zone<0) return o;
					// 22 is the last one in the mesh
					float turn = v.vertex.x*LAST/22;
					float force = sign(turn)*saturate((abs(turn)-STABLE)/(LAST-STABLE));
					place = Around(zone*60+30+turn)*1.13;
					size = index==0?0.075:0.055*(1-0.9*saturate(force));
					alpha = max(1-0.92*saturate(-force),0.12);
					if(index==0) mode = 1-mode;
					else number += index;
					pose = IconPose(own,mode);
				}
				o.panel = place+mul(pose,shape)*size;
				o.pos = UnityObjectToClipPos(float4(o.panel,0,1));
				o.uv = shape;
				o.data = float4(kind,Layer(own,mode,number,softness),own==4?0:soft,alpha);
				// the winter mix is three snowflakes at once
				if(kind==1 && own==4 && softness>0.93) o.data.x = 8;
				return o;
			}

			// 1 inside of a line
			float Line(float distance,float width)
			{
				float pixel = max(fwidth(distance),0.0001);
				return saturate((width-abs(distance))/pixel+0.5);
			}

			// more than 0 inside of a zone, middle is its direction
			float Zone(float2 p,float2 middle)
			{
				float r = length(p);
				float side = abs(p.x*middle.y-p.y*middle.x);
				return min(min(r-RING,1-r),dot(p,middle)*0.5-side*0.8660254-GAP);
			}

			float4 Over(float4 back,float4 color)
			{
				float alpha = color.a+back.a*(1-color.a);
				return float4((color.rgb*color.a+back.rgb*back.a*(1-color.a))/max(alpha,0.0001),alpha);
			}

			float4 Panel(float2 p)
			{
				float zone = round(_Cursor.z);
				float r = length(p);
				float turn = atan2(p.x,p.y)/RAD;
				turn += turn<0?360:0;
				float pixel = max(fwidth(r),0.0001);

				float window = saturate((r-HUB)/pixel+0.5);
				float4 color = float4(0,0,0,_Dark*smoothstep(1.4,0.95,r)*(zone<0?1:window));

				// the zones, there is an empty place between them
				float mine = min(floor(turn/60),5);
				float inside = Zone(p,Around(mine*60+30));
				if(mine==zone) color = Over(color,float4(1,1,1,0.12*saturate(inside/pixel+0.5)));
				color = Over(color,float4(_Lines.rgb,_Lines.a*saturate((0.005-abs(inside))/pixel+0.5)));

				if(zone<0)
				{
					// the edge never gets sharper than a pixel
					float radius = Snail(_Cone.x);
					float paint = saturate((1-r/radius)/max(_Brush.z,pixel*1.5/radius));
					color = Over(color,float4(_Color.rgb,paint));

					float hold = _Cursor.w;
					float t = turn/360;
					float snail = saturate((0.006+0.003*hold-abs(r-Snail(t)))/pixel+0.5);
					float seam = saturate((0.006-abs(p.x))/pixel+0.5)*(p.y>Snail(0) && p.y<Snail(1)?1:0);
					color = Over(color,float4(_Accent.rgb,max(snail,seam)*lerp(0.5,1,hold)));
					float2 mark = p-Around(_Cone.x*360)*radius;
					color = Over(color,float4(_Accent.rgb,saturate((0.022+0.01*hold-length(mark))/pixel+0.5)));
				}
				else
				{
					// the frame of what a click gives
					float2 click = p-Around(zone*60+30)*1.13;
					color = Over(color,float4(_Accent.rgb,Line(length(click)-0.11,0.005)));
				}
				color = Over(color,float4(_Accent.rgb,Line(r-HUB,zone<0?0.014:0.009)));
				return color;
			}

			float4 frag(v2f i) : SV_Target
			{
				UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
				float kind = round(i.data.x);
				float2 dx = ddx(i.uv);
				float2 dy = ddy(i.uv);
				if(kind==0) return Panel(i.panel);
				if(kind==5) return float4(_Color.rgb,0.3*(1-i.uv.x)*(1-i.uv.x));

				if(kind==7)
				{
					float2 middle = Around(round(_Cursor.z)*60+30);
					float side = abs(i.panel.x*middle.y-i.panel.y*middle.x);
					float along = dot(i.panel,middle);
					float away = side*cos(STABLE*RAD)-along*sin(STABLE*RAD);
					float pixel = max(fwidth(length(i.panel)),0.0001);
					float inside = saturate(Zone(i.panel,middle)/pixel+0.5)*(along>0?1:0);
					// a dark rim, so they are seen on any paint
					float dark = saturate((0.011-abs(away))/pixel+0.5)*0.5;
					float light = saturate((0.005-abs(away))/pixel+0.5);
					float4 lines = Over(float4(0,0,0,dark),float4(_Lines.rgb,light));
					lines.a *= inside;
					return lines;
				}
				if(kind==6)
				{
					// a dark rim, so it is seen on a white paint too
					float ring = length(i.panel-_Cursor.xy)-0.035;
					float hand = length(i.panel-_Cone.zw);
					float width = 0.006+0.006*_Cursor.w;
					float dark = max(Line(ring,width+0.006),Line(hand,0.021));
					return Over(float4(0,0,0,0.6*dark),float4(1,1,1,max(Line(ring,width),Line(hand,0.014))));
				}

				if(kind==8)
				{
					float mix = 0;
					for(int n=0;n<3;n++)
					{
						float2 p = (i.uv-Around(n*120+60)*0.54)/0.48;
						if(dot(p,p)<1.2) mix = max(mix,Shape(p,dx/0.48,dy/0.48,7+n*2,0));
					}
					return float4(_Color.rgb,mix);
				}

				float alpha = Shape(i.uv,dx,dy,i.data.y,i.data.z)*i.data.w;
				if(kind==2)
				{
					// big drops are cut by the borders of the zone
					float inside = Zone(i.panel,Around(round(_Cursor.z)*60+30));
					alpha *= saturate(inside/max(fwidth(length(i.panel)),0.0001)+0.5);
				}
				return float4(_Color.rgb,alpha);
			}
			ENDCG
		}
	}
}
