Shader "Jam/Paper Flight beat lights"
{
    Properties { _BeatLights ("Beat index, pulse, approach, count-in", Vector) = (-1,0,0,1) }
    SubShader {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Pass {
            Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            struct app { float4 pos:POSITION; float2 uv:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct vary { float4 pos:SV_POSITION; float2 xy:TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            float4 _BeatLights;
            vary vert(app v)
            {
                vary o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos=UnityObjectToClipPos(v.pos);
                o.xy=(v.uv-.5)*float2(9.2,1.25);
                return o;
            }
            fixed4 frag(vary i):SV_Target
            {
                // One fixed star per beat, with a little space between the two groups of four.
                float halfCount=_BeatLights.w>.5?2:4;
                float inner=halfCount==2?.5:.70;
                float rank=clamp(floor(abs(i.xy.x)-inner+.5),0,halfCount-1);
                float index=i.xy.x<0?halfCount-1-rank:halfCount+rank;
                float2 p=abs(float2(abs(i.xy.x)-inner-rank,i.xy.y));
                float radius=length(p);
                float selected=1-step(.5,abs(index-_BeatLights.x));
                float upcoming=1-step(.5,abs(index-fmod(_BeatLights.x+1,2*halfCount)));
                float pulse=selected*_BeatLights.y;
                float approach=upcoming*_BeatLights.z;
                float gold=selected*step(6.5,index);
                float core=1-smoothstep(.025,.083+.072*pulse+.030*approach,radius);
                float halo=(1-smoothstep(.04,.42+.12*gold,radius))*(.30*pulse+.12*approach);
                float rays=(1-smoothstep(.012,.060,min(p.x,p.y)))*
                    (1-smoothstep(.08,.51,max(p.x,p.y)))*gold*pulse;
                half3 cool=lerp(half3(.48,.65,.70),half3(.77,.95,1),saturate(pulse+.45*approach+.20*selected));
                half3 warm=lerp(half3(.93,.66,.33),half3(1,.88,.64),core*pulse);
                half3 color=lerp(cool,warm,gold);
                #ifndef UNITY_COLORSPACE_GAMMA
                color=GammaToLinearSpace(color);
                #endif
                return fixed4(color,saturate(core*(.55+.21*selected+.22*pulse+.13*approach)+halo+.80*rays));
            }
            ENDCG
        }
    }
}
