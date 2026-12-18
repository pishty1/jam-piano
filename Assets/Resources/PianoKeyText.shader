Shader "Jam/Keytop lettering"
{
    Properties { _MainTex ("Font atlas", 2D) = "white" {} }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            struct Input { float4 vertex : POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Output { float4 vertex : SV_POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; UNITY_VERTEX_OUTPUT_STEREO };
            Output vert(Input v)
            {
                Output o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }
            fixed4 frag(Output i) : SV_Target
            {
                if (i.uv.x < 0)
                {
                    float2 local = float2(i.uv.x + 2, i.uv.y);
                    float2 edges = min(local, 1 - local);
                    float edge = min(edges.x, edges.y);
                    float aa = max(fwidth(edge), .001);
                    float frame = 1 - smoothstep(.065 - aa, .065 + aa, edge);
                    return fixed4(lerp(i.color.rgb, fixed3(.95,.98,1), frame), 1);
                }
                return fixed4(i.color.rgb, i.color.a * tex2D(_MainTex,i.uv).a);
            }
            ENDCG
        }
    }
}
