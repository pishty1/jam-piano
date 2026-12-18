Shader "Jam/Folded note foil"
{
    Properties {
        _Accent ("Note tint", Color) = (.62,.85,.79,1)
        _SunDir ("Starlight", Vector) = (.46,.30,1,0)
        _Open ("Unfold", Float) = 0
        _Contact ("Contact light", Float) = 0
        _Strength ("Centering", Float) = 0
    }
    SubShader {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Pass {
            Cull Off ZWrite On
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            struct app {float4 p:POSITION; float3 n:NORMAL; float4 hinge:TEXCOORD1; fixed4 color:COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID};
            struct vary {float4 pos:SV_POSITION; half3 shade:TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO};
            float4 _Accent,_SunDir;
            float _Open,_Strength,_Contact;
            float3 rotateHinge(float3 v,float3 axis,float s,float c) {
                return v*c+cross(axis,v)*s+axis*dot(axis,v)*(1-c);
            }
            vary vert(app v) {
                vary o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float travel=1-pow(1-_Open,2.6);
                float3 hinge=float3(v.hinge.xy,-.06),radial=float3(v.hinge.zw,0);
                float3 axis=float3(-radial.y,radial.x,0);
                float s,c; sincos(-1.62*travel,s,c);
                float3 p=rotateHinge(v.p.xyz-hinge,axis,s,c)*(1-smoothstep(.22,1,_Open));
                p+=hinge+radial*travel*(.33+.29*_Strength)+float3(0,0,.17*travel);
                o.pos=UnityObjectToClipPos(float4(p,1));
                float3 wn=normalize(UnityObjectToWorldNormal(rotateHinge(v.n,axis,s,c)));
                float3 eye=normalize(WorldSpaceViewDir(float4(p,1)));
                if(dot(wn,eye)<0)wn=-wn;
                float3 refl=reflect(-eye,wn);
                float sky=smoothstep(-.32,.65,refl.y);
                float horizon=1-smoothstep(.015,.20,abs(refl.y+.07));
                float sun=pow(saturate(dot(refl,normalize(_SunDir.xyz))),16);
                float facing=saturate(dot(wn,eye));
                float finish=v.color.r;
                float3 pigment=lerp(_Accent.rgb*.32,_Accent.rgb,finish);
                float3 env=lerp(float3(.13,.23,.25),float3(.83,.91,.96),sky);
                float3 col=pigment*(.43+finish*.50)+env*(.14+finish*.33)
                    +float3(1,.86,.62)*(sun*.67+horizon*.25)*finish;
                float grazing=pow(1-facing,2);
                float sheen=.5+.5*refl.x;
                col+=grazing*lerp(float3(.06,.20,.21),float3(.22,.10,.23),sheen)*(.34+.66*finish);
                float flash=_Contact*(1-smoothstep(.04,.57,_Open))*(.54+.38*_Strength);
                col=lerp(col,float3(1,.97,.84),flash*(.42+.58*finish));
                #ifndef UNITY_COLORSPACE_GAMMA
                col=GammaToLinearSpace(saturate(col));
                #endif
                o.shade=col;return o;
            }
            fixed4 frag(vary i):SV_Target {return fixed4(i.shade,1);}
            ENDCG
        }
    }
}
