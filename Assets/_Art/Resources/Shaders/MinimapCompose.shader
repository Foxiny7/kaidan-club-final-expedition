// The explorer's minimap (rework 7.10, 2026-12-03): one disc drawn by Graphics.DrawTexture from the HUD
// (NetworkPlayer.Minimap.cs). _MainTex is the floor's plan (Tools~/minimap_plan.py); the shader turns it round the
// player, cuts the disc and draws over it: the room the player is in, the containers (amber unopened, jade opened),
// the ways (a glowing line, its dashes running toward the place), how far the steps carry (a dashed ring and ripples),
// the view cone, the compass ticks on the rim, a vignette and a little grain.
// Coordinates: the house's (Gameplay local) x / z in metres. The disc: p in -1..1, y up = ahead.
// Colours: worked in sRGB, as the painter and HudSkin give them (the plan is read back to sRGB first), and turned to
// linear at the end when the project draws in linear.
Shader "Hidden/Hako/MinimapCompose"
{
    Properties
    {
        _MainTex ("Plan", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" "RenderType" = "Transparent" }
        Cull Off
        ZWrite Off
        ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _Plan;       // plan's minX, minZ, 1 / sizeX, 1 / sizeZ
            float4 _View;       // centre x, z; radius in metres; the disc's size in screen pixels
            float4 _Turn;       // cos, sin of the map's turn; north's angle on screen (radians, clockwise from up); time
            float4 _Look;       // facing on screen (x right, y up); cone on (0 / 1); opacity
            float4 _Here;       // the room the player is in: minX, minZ, maxX, maxZ (all 0: none)
            float4 _Sound;      // step range (m); ripple phase 0..1; strength (0: not moving); 0
            float _BoxCount;
            float4 _Boxes[64];  // centre x, z; half size x, z
            float4 _BoxState[64]; // x: 1 unopened, 2 opened (empty), 3 opened with things left (2026-12-05)
            float _SegCount;
            float4 _Segs[64];   // a.x, a.z, b.x, b.z
            float4 _SegInfo[64]; // distance along the way at a; strength (other floors fainter); which way (0 / 1); 0
            float4 _WayColors[2]; // each way's colour, its route's (sRGB, NetworkPlayer.RouteColour)

            static const float3 Paper = float3(.91, .88, .82);
            static const float3 Pale = float3(.87, .5, .43);
            static const float3 Ink = float3(.016, .018, .026);
            static const float3 Amber = float3(.96, .72, .24);
            static const float3 Jade = float3(.36, .8, .6);
            static const float3 Blue = float3(.36, .6, 1.0);

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                return o;
            }

            float Box(float2 p, float2 extent)
            {
                float2 d = abs(p) - extent;
                return length(max(d, 0)) + min(max(d.x, d.y), 0);
            }

            float Hash(float2 p)
            {
                return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 p = i.uv * 2 - 1;
                float r = length(p);
                float px = 2 / max(_View.w, 1);              // one screen pixel, in disc units
                float disc = saturate((1 - r) / px);
                if (disc <= 0) return 0;

                float radius = _View.z;
                float mpp = radius * px;                      // metres per screen pixel
                float2 m = p * radius;                        // metres: across, ahead
                float c = _Turn.x, s = _Turn.y;
                float2 w = _View.xy + float2(m.x * c + m.y * s, -m.x * s + m.y * c);
                float time = _Turn.w;

                // The ground beyond the plan: ink with a faint 2 m grid.
                float3 col = float3(.03, .04, .048);
                float2 grid = abs(frac(w * .5 + .5) - .5) * 2;
                col += .03 * saturate(1 - min(grid.x, grid.y) / mpp);

                float2 uv = (w - _Plan.xy) * _Plan.zw;
                float4 plan = tex2D(_MainTex, uv);
                if (uv.x < 0 || uv.y < 0 || uv.x > 1 || uv.y > 1) plan = 0;
                #ifndef UNITY_COLORSPACE_GAMMA
                plan.rgb = LinearToGammaSpace(plan.rgb);
                #endif
                // The plan is painted as dark as the house; on the HUD it has to read: the darks lifted, the walls kept.
                plan.rgb = 1 - pow(saturate(1 - plan.rgb), 1.7);
                col = lerp(col, plan.rgb, plan.a);

                // The room the player is in: lifted and warmed, a pale red line inside its walls.
                float2 hereHalf = (_Here.zw - _Here.xy) * .5;
                if (hereHalf.x > 0)
                {
                    float d = Box(w - (_Here.xy + _Here.zw) * .5, hereHalf);
                    float inRoom = saturate(-d / mpp + .5);
                    col = lerp(col, col * 1.3 + float3(.03, .016, .01), inRoom);
                    float edge = saturate(1.2 - abs(d + .16) / mpp);
                    col = lerp(col, Pale, edge * .75);
                }

                // The containers.
                for (int k = 0; k < 64; k++)
                {
                    if (k >= (int)_BoxCount) break;
                    float4 b = _Boxes[k];
                    float d = Box(w - b.xy, b.zw) - .04;
                    float fill = saturate(-d / mpp + .5);
                    float ring = saturate(1.1 - abs(d + mpp * .8) / mpp);
                    if (_BoxState[k].x > 2.5)
                    {
                        col = lerp(col, Blue * .55, fill * .55);
                        col = lerp(col, Blue, ring);
                    }
                    else if (_BoxState[k].x > 1.5)
                    {
                        col = lerp(col, Jade * .55, fill * .45);
                        col = lerp(col, Jade, ring);
                    }
                    else
                    {
                        float glow = exp(-max(d, 0) / .18) * (1 - fill);
                        col += Amber * glow * .12;
                        col = lerp(col, Amber, fill * .9);
                        col = lerp(col, float3(.12, .07, .02), ring * .85);
                    }
                }

                // The ways, each in its route's colour: a dark casing, a soft glow, the line, and dashes running toward
                // the place.
                float best = 1e5, along = 0, strength = 0, which = 0;
                for (int q = 0; q < 64; q++)
                {
                    if (q >= (int)_SegCount) break;
                    float2 a = _Segs[q].xy, b = _Segs[q].zw;
                    float2 ab = b - a;
                    float len2 = max(dot(ab, ab), 1e-6);
                    float t = saturate(dot(w - a, ab) / len2);
                    float d = length(w - (a + ab * t));
                    if (d < best)
                    {
                        best = d;
                        along = _SegInfo[q].x + t * sqrt(len2);
                        strength = _SegInfo[q].y;
                        which = _SegInfo[q].z;
                    }
                }
                if (strength > 0)
                {
                    float3 way = which > .5 ? _WayColors[1].rgb : _WayColors[0].rgb;
                    float d = best / mpp;
                    col = lerp(col, way, exp(-d * d / 40) * .35 * strength);
                    col = lerp(col, Ink, saturate(3.4 - d) * .55 * strength);
                    float core = saturate(2.1 - d);
                    col = lerp(col, way, core * strength);
                    float dash = frac((along - time * 2.4) / 1.6);
                    float bright = smoothstep(0, .1, dash) * (1 - smoothstep(.32, .42, dash));
                    col = lerp(col, lerp(way, float3(1, 1, 1), .72), core * bright * .75 * strength);
                }

                // How far the steps carry: a dashed ring, and ripples going out to it while moving.
                if (_Sound.z > 0)
                {
                    float dist = length(m);
                    float angle = atan2(m.x, m.y);
                    float dashes = step(.45, frac(angle / 6.2831853 * 56));
                    col = lerp(col, Paper, saturate(1.3 - abs(dist - _Sound.x) / mpp) * dashes * .5 * _Sound.z);
                    for (int n = 0; n < 3; n++)
                    {
                        float f = frac(_Sound.y + n / 3.0);
                        float wave = saturate(1.6 - abs(dist - f * _Sound.x) / mpp) * (1 - f) * (1 - f);
                        col = lerp(col, Paper, wave * .55 * _Sound.z);
                    }
                }

                // The view cone, from the middle.
                if (_Look.z > 0 && r > 1e-4)
                {
                    float facing = dot(p / r, _Look.xy);
                    float cone = smoothstep(.72, .87, facing);
                    float fall = saturate(1 - r / .6);
                    col += Paper * cone * fall * fall * .14;
                }

                // Vignette and grain.
                col *= lerp(1, .62, smoothstep(.6, 1, r));
                col += (Hash(floor(i.uv * _View.w) + floor(time * 12)) - .5) * .03;

                // The rim: compass ticks every 15 degrees (longer every 90, north's red), a thin bright ring, a dark edge.
                float screenAngle = atan2(p.x, p.y);
                float fromNorth = screenAngle - _Turn.z;
                float step15 = 0.2617994;
                float tick = abs(frac(fromNorth / step15 + .5) - .5) * step15 * r / px;     // pixels from the nearest tick
                float major = abs(frac(fromNorth / (step15 * 6) + .5) - .5) < .02 ? 1 : 0;
                float north = abs(frac(fromNorth / 6.2831853 + .5) - .5) < .01 ? 1 : 0;
                float inner = major > 0 ? .885 : .925;
                float onTick = saturate(1 - tick / (major > 0 ? 1.4 : .8)) * step(inner, r) * step(r, .962);
                col = lerp(col, north > 0 ? float3(.85, .2, .16) : Paper, onTick * (major > 0 ? .9 : .5));
                col = lerp(col, Paper, saturate(1 - abs(r - .968) / (px * 1.2)) * .5);
                col = lerp(col, Ink, smoothstep(.975, 1, r) * .7);

                col = saturate(col);
                #ifndef UNITY_COLORSPACE_GAMMA
                col = GammaToLinearSpace(col);
                #endif
                return float4(col, disc * _Look.w);
            }
            ENDCG
        }
    }
}
