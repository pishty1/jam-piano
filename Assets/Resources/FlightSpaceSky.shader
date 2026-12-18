Shader "Jam/Orbital sky"
{
    Properties {
        _SkyTex ("Celestial panorama", 2D) = "black" {}
        _DustTex ("Cosmic dust field", 2D) = "black" {}
        _DustMotion ("Drift and strike ages", Vector) = (1,0,2,2)
    }
    SubShader {
        Tags { "Queue"="Background" "RenderType"="Background" }
        Pass {
            Cull Off ZWrite Off
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _SkyTex, _DustTex;
            float4 _DustMotion;
            struct App { float4 p:POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Vary { float4 p:SV_POSITION; float3 direction:TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            Vary vert(App v) {
                Vary o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.p=UnityObjectToClipPos(v.p);o.direction=v.p.xyz;return o;
            }
            half passingLight(half age,half along) {
                half envelope=smoothstep(0,.25,age)*(1-smoothstep(.88,1.6,age));
                half distance=along-(age*.98-.70);
                return envelope*exp2(-8*distance*distance);
            }
            fixed4 frag(Vary i):SV_Target {
                float3 d=normalize(i.direction);
                float2 uv=float2(atan2(d.x,d.z)*.159154943+.5,asin(clamp(d.y,-1,1))*.318309886+.5);
                float2 dx=ddx(uv),dy=ddy(uv);
                dx.x-=round(dx.x);dy.x-=round(dy.x);
                half3 sky=tex2Dgrad(_SkyTex,uv,dx,dy).rgb;
                half3 field=tex2Dgrad(_DustTex,uv,dx,dy).rgb;
                half along=dot(d,half3(.79,.27,.20));
                half2 flowPhase=half2(along*4.7+field.b*6.0,along*2.6-field.b*5.4);
                half drift=.097*dot(sin(flowPhase),_DustMotion.xy);
                half crossDust=field.r*2-1+drift;
                half fold=exp2(-9*abs(crossDust+.11));
                half silk=exp2(-34*abs(crossDust+.11));
                half glint=exp2(-62*abs(crossDust+.172+.026*sin(flowPhase.x+_DustMotion.x)));
                half hem=exp2(-23*abs(crossDust-.15-.08*sin(flowPhase.y)));
                half mixTint=saturate(.50+.52*sin(flowPhase.x*.79+_DustMotion.y*.65));
                half3 dye=lerp(half3(.092,.028,.155),half3(.016,.148,.151),mixTint);
                half response=passingLight(_DustMotion.z,along)+passingLight(_DustMotion.w,along);
                half3 glow=dye*(fold*.72+silk*.48)+half3(.13,.047,.095)*hem*.68+half3(.052,.071,.104)*glint;
                glow+=response*(fold*.63+hem*.75)*half3(.104,.060,.142);
                #ifdef UNITY_COLORSPACE_GAMMA
                sky=GammaToLinearSpace(sky);
                #endif
                sky+=field.g*glow;
                #ifdef UNITY_COLORSPACE_GAMMA
                sky=LinearToGammaSpace(sky);
                #endif
                return fixed4(sky,1);
            }
            ENDCG
        }
    }
}
