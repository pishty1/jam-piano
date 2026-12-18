Shader "Jam/Grand flock" {
 SubShader { Pass {
 Cull Off
 CGPROGRAM
 #pragma target 4.5
 #pragma vertex vert
 #pragma fragment frag
 #pragma multi_compile_instancing
 #include "UnityCG.cginc"
 struct Bird {float4 pose; float4 motion;};
 StructuredBuffer<Bird> _Birds;
 StructuredBuffer<float2> _Facing;
 struct Input {float4 vertex:POSITION; float2 uv:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID};
 struct Output {float4 pos:SV_POSITION; half3 color:COLOR; UNITY_VERTEX_OUTPUT_STEREO};
 Output vert(Input v){
    Output o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    uint id=(uint)v.uv.x; Bird b=_Birds[id];
    float2 s,c;
    sincos(_Facing[id],s,c);
    float3 forward=float3(s.x*c.y,s.y,c.x*c.y);
    float3 side=float3(c.x,0,-s.x);
    float3 up=cross(forward,side);
    float light=b.pose.w;
    float size=.008+.030*light;
    float wing=sin(_Time.y*6.5+b.motion.w*18)*.36;
    float3 p=b.pose.xyz+size*(side*v.vertex.x+up*(v.vertex.y+wing*abs(v.vertex.x))+forward*v.vertex.z);
    o.pos=UnityObjectToClipPos(float4(p,1));
    float hue=float((21+id%88)%12)/12.;
    float3 pigment=.5+.5*cos(6.283185*(hue+float3(0,.67,.33)));
    o.color=lerp(.10+.90*pigment,float3(1,.96,.86),v.uv.y*.85)*(.13+1.03*light);
    return o;
 }
 fixed4 frag(Output i):SV_Target{return fixed4(i.color,1);}
 ENDCG
 } }
}
