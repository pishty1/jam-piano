Shader "Jam/Note resonance"
{
    Properties {
        _Accent ("Note tint", Color) = (1,1,1,1)
        _Open ("Age", Float) = 0
        _Strength ("Centering", Float) = 0
    }
    SubShader {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Pass {
            Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            struct app {float4 p:POSITION;float2 uv:TEXCOORD0;UNITY_VERTEX_INPUT_INSTANCE_ID};
            struct vary {float4 pos:SV_POSITION;float2 xy:TEXCOORD0;UNITY_VERTEX_OUTPUT_STEREO};
            float _Open,_Strength;float4 _Accent;
            vary vert(app v){
                vary o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos=UnityObjectToClipPos(v.p);o.xy=v.uv*2-1;return o;
            }
            fixed4 frag(vary i):SV_Target {
                half2 p=abs(i.xy);
                half lengthScale=.20+.68*_Strength;
                half phase=1-smoothstep(.11,1,_Open);
                half tail=(.39+.61*(1-pow(1-_Open,3)))*lengthScale;
                half horizontal=exp(-p.y*104)*(1-smoothstep(0,tail,p.x));
                half vertical=exp(-p.x*114)*(1-smoothstep(0,tail*.68,p.y));
                half core=exp(-length(p)*24)*(1-smoothstep(0,.65,_Open));
                half alpha=saturate(max(horizontal,vertical)*.83+core)*phase;
                half3 col=lerp(_Accent.rgb,half3(1,.98,.91),saturate(core+vertical*.29));
                #ifndef UNITY_COLORSPACE_GAMMA
                col=GammaToLinearSpace(col);
                #endif
                return fixed4(col,alpha);
            }
            ENDCG
        }
    }
}
