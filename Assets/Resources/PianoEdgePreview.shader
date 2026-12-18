Shader "Jam/Live camera edges"
{
    Properties {
        _MainTex ("Camera and edge strength", 2D) = "black" {}
        _KeyIds ("Predicted note masks", 2D) = "black" {}
        _Palette ("Note colors", 2D) = "white" {}
        _ShowMasks ("Show masks", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent+12" "RenderType"="Transparent" }
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex, _KeyIds, _Palette;
            float4 _Palette_TexelSize;
            float _ShowMasks;
            float4x4 _Exposure;
            struct Input { float4 vertex : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Output { float4 vertex : SV_POSITION; float3 cameraUV : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            Output vert(Input v)
            {
                Output o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.vertex = UnityObjectToClipPos(v.vertex);
                float4 world = mul(unity_ObjectToWorld,v.vertex);
                o.cameraUV = mul(_Exposure,world).xyz;
                return o;
            }
            fixed4 frag(Output i) : SV_Target
            {
                clip(i.cameraUV.z-.015);
                float2 uv = i.cameraUV.xy/i.cameraUV.z;
                clip(min(min(uv.x,uv.y),min(1-uv.x,1-uv.y)));
                if (_ShowMasks > .5) {
                    float id = floor(tex2D(_KeyIds,uv).r*255.0+.5);
                    clip(id-.5);
                    return tex2D(_Palette,float2((id-.5)*_Palette_TexelSize.x,.5));
                }
                fixed strength = smoothstep(.12,.76,tex2D(_MainTex,uv).a);
                fixed3 tint = fixed3(1,.17,.64);
                return fixed4(tint,strength*.96);
            }
            ENDCG
        }
    }
}
