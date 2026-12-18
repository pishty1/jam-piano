Shader "Jam/PianoProjection"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            float4 _FingerSpots[10]; // keyboard-local fingertip xyz, tracking opacity
            float _Travel[128], _PulseEnds[128], _Now, _PulseDuration;
            struct Input { float4 vertex : POSITION; fixed4 color : COLOR; float2 key : TEXCOORD1; float3 divider : TEXCOORD2; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Output {
                float4 position : SV_POSITION;
                fixed4 color : COLOR;
                float4 surfacePoint : TEXCOORD0;
                float2 press : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Output vert(Input v)
            {
                Output o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                v.vertex.xz += v.divider.xy;
                o.position = UnityObjectToClipPos(v.vertex);
                o.color = v.divider.z > .5 ? fixed4(.065,.075,.09,1) : v.color;
                o.surfacePoint = float4(v.vertex.xyz, v.key.y);
                o.press.y = _Travel[(int)v.key.x];
                o.press.x = saturate((_PulseEnds[(int)v.key.x] - _Now) / _PulseDuration);
                return o;
            }
            fixed4 frag(Output i) : SV_Target
            {
                float shadow = 0, rim = 0;
                for (int f = 0; f < 10; f++)
                {
                    float4 spot = _FingerSpots[f];
                    if (spot.w <= 0) continue;
                    float height = spot.y - i.surfacePoint.y;
                    if (height <= -.035 || height >= .085) continue;
                    float lift = saturate(height / .085);
                    float radius = lerp(.005, .009, lift);
                    float dist = length((i.surfacePoint.xz - spot.xz) * float2(1,.78)) / radius;
                    float opacity = lerp(1,.28,lift) * spot.w * smoothstep(-.035,-.025,height) * (1 - smoothstep(.075,.085,height));
                    shadow = max(shadow, (1 - smoothstep(.48,1.15,dist)) * opacity);
                    rim = max(rim, (1 - smoothstep(.09,.32,abs(dist-.86))) * opacity);
                }
                fixed4 c = i.color;
                c.rgb = lerp(c.rgb, float3(.055,.032,.09), shadow*.82);
                c.rgb = lerp(c.rgb, float3(.91,.84,1), rim*.85);
                // A dark leading edge makes the warm flash readable on ivory,
                // and the light core stays visible on black or blue keys.
                float z = i.surfacePoint.w;
                float gap = abs(z - i.press.x);
                float envelope = saturate(i.press.x * 6);
                float edge = (1 - smoothstep(.10,.19,gap)) * envelope;
                float crest = (1 - smoothstep(.035,.09,gap)) * envelope;
                float held = smoothstep(.12,.85,i.press.y);
                float foot = smoothstep(.79,.84,z) * held;
                float stripe = smoothstep(.87,.91,z) * held;
                c.rgb = lerp(c.rgb,float3(.12,.065,.12),max(edge,foot)*.94);
                c.rgb = lerp(c.rgb,float3(1,.89,.69),max(crest,stripe));
                return c;
            }
            ENDCG
        }
    }
}
