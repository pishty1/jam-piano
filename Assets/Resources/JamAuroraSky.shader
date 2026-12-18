Shader "Jam/Aurora sky"
{
 Properties { _Notes ("Played notes", 2D)="black" {} _ChartNotes ("Note lettering", 2D)="black" {} }
 SubShader { Tags { "Queue"="Background" }
 Pass {
 Cull Front ZWrite Off
 CGPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #pragma multi_compile_instancing
 #pragma multi_compile_local_fragment __ JAM_FLOCK
 #include "UnityCG.cginc"
 struct Input { float4 vertex:POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
 struct Output { float4 pos:SV_POSITION; float3 dir:TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
 sampler2D _Notes, _ChartNotes;
 #if defined(JAM_FLOCK)
 float4 _ChartPointer, _ChartFaces, _ChartRoles;
 float4 _ChartPitches[12], _OctaveColors[9], _ScaleNotes[12];
 float3 octaveColor(int mask,int sector,float offset) {
     [unroll] for(int o=0;o<9;o++){
         if((mask & (1<<o))!=0){
             if(sector==0){
                 float position=clamp(o+offset,0,8);
                 int lo=(int)floor(position);
                 return lerp(_OctaveColors[lo].rgb,_OctaveColors[min(lo+1,8)].rgb,frac(position));
             }
             sector--;
         }
     }
     return float3(.98,.48,.12);
 }
 // Horizontal fifths and rising major thirds form the two axes of the Tonnetz.
 int pitchAt(float2 node) { return (int)floor(frac((7*node.x+4*node.y)/12.0+.00001)*12); }
 float heldAt(float2 node) { return saturate(_ChartPitches[pitchAt(node)].x); }
 float band(float r,float radius,float width,float aa) {
     return 1-smoothstep(width,width+aa,abs(r-radius));
 }
 float strikeWave(float r,float remaining,float aa) {
     return remaining*band(r,.17+.24*(1-remaining),.011,aa);
 }
 #endif
 float _Harmony,_Beat,_Echo;
 float4 _Motion, _Flock;
 Output vert(Input v){
     Output o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
     o.pos=UnityObjectToClipPos(v.vertex); o.dir=v.vertex.xyz; return o;
 }
 fixed4 frag(Output i):SV_Target {
     float3 d=normalize(i.dir);
     #if defined(JAM_FLOCK)
     float haze=exp2(-4*abs(d.y-.12));
     float3 dusk=lerp(float3(.003,.002,.013),float3(.010,.014,.038),haze);
     float angle=atan2(d.x,d.z);
     float elevation=asin(clamp(d.y,-1,1));
     // Double the lattice density, with a little extra room for the lettering in VR.
     float2 field=float2(angle,elevation-.16)*8.0;
     float row=field.y/0.8660254;
     float2 grid=float2(field.x-.5*row,row);
     float2 base=floor(grid), f=frac(grid);
     float upper=step(1,f.x+f.y);
     float2 tip=base+upper;
     float a=heldAt(base+float2(1,0)), b=heldAt(base+float2(0,1)), c=heldAt(tip);
     float chord=a*b*c;
     // Each distance is paired with the two notes at the ends of that edge.
     float3 seams=float3(lerp(f.y,1-f.x,upper),lerp(f.x,1-f.y,upper),abs(1-f.x-f.y));
     float seam=min(min(seams.x,seams.y),seams.z);
     float connected=saturate(dot(step(seams,seam+.0001),float3(a*c,b*c,a*b)));
     float2 nearest=round(grid);
     float2 offset=grid-nearest;
     float2 local=float2(offset.x+.5*offset.y,.8660254*offset.y);
     int pitch=pitchAt(nearest);
     float4 state=_ChartPitches[pitch];
     float3 scaleNote=_ScaleNotes[pitch].xyz;
     float r=length(local), held=saturate(state.x);
     // Differentiating the continuous field avoids spikes where the nearest node changes.
     float aa=max(.002,max(fwidth(field.x),fwidth(field.y)));
     float wireWidth=.004+.006*connected;
     float wire=1-smoothstep(wireWidth,wireWidth+max(.004,fwidth(seam)),seam);
     float phase=frac(_Beat+pitch/12.0);
     float radius=.145+.003*held*sin(6.283*phase);
     float ring=band(r,radius,.003+.002*held,aa);
     float disc=1-smoothstep(.128,.128+aa,r);
     float octaveRing=0;
     int sector=0;
     if(state.x>1.5){
         // A steady outer rim, split into one arc per sounding octave.
         float turns=atan2(local.y,local.x)/6.2831853;
         sector=(int)floor(frac(turns)*state.x);
         float arc=abs(frac(turns*state.x+.5)-.5);
         octaveRing=band(r,.224,.008,aa)*smoothstep(.06,.14,arc);
     }
     // Preserve two distinct wavefronts even for attacks in one input frame.
     float previous=min(state.z,max(0,state.y-.20));
     float strike=max(strikeWave(r,state.y,aa),strikeWave(r,previous,aa));
     // The upper atlas half contains the original letters, the lower half their bold forms.
     float2 tile=float2(fmod(pitch,4),2-floor(pitch*.25)+3*(1-scaleNote.y));
     float labelSize=.245+.020*scaleNote.y+.016*scaleNote.z;
     float2 glyphUV=clamp(local/labelSize+.5,.01,.99);
     // Signed distance keeps stems crisp at different viewing angles and sizes.
     float glyphDist=(tex2D(_ChartNotes,(tile+glyphUV)/float2(4,6)).r-.5)*32;
     float edgeAA=clamp(.5*fwidth(glyphDist),.45,4)*(1-.08*scaleNote.y);
     float stemDist=glyphDist-.8*scaleNote.y;
     float lettering=smoothstep(-edgeAA,edgeAA,stemDist)*disc;
     float outerGlyph=smoothstep(-edgeAA,edgeAA,stemDist+4.75)*disc;
     float letterBorder=max(0,outerGlyph-lettering)*scaleNote.y;
     float window=(1-smoothstep(1.48,1.65,abs(angle)))*(1-smoothstep(.74,1.0,abs(elevation-.16)));
     float chordWave=.5+.5*cos(6.283*(_Beat*.65-field.x*.5-field.y*.29));
     float3 edgeColor=lerp(float3(.045,.095,.16),float3(.025,.67,.75),connected);
     float glow=exp2(-56*seam);
     float3 chart=(wire+glow*(.12+.24*connected))*edgeColor*(1+.22*chord*chordWave)
         *smoothstep(.12,.19,r);
     // Only a complete face lights up. The wash recedes beneath the note labels.
     float faceWash=chord*smoothstep(.105,.19,r);
     chart+=faceWash*lerp(float3(.016,.115,.122),float3(.033,.21,.22),smoothstep(0,.30,seam));
     float3 ink=octaveColor((int)state.w,sector,scaleNote.x);
     float rimGlow=exp2(-60*abs(r-radius));
     float3 rimColor=lerp(float3(.12,.16,.24),ink,held);
     chart+=disc*lerp(float3(.012,.009,.025),ink*(.09+.23*smoothstep(.045,.13,r)),held);
     chart+=(ring+rimGlow*(.24+.38*held))*rimColor;
     chart+=octaveRing*ink+strike*lerp(ink,float3(1,1,1),.14);
     // A steady diamond sits clear of both the letter and the octave rim.
     float diamond=abs(local.x)+.78*abs(local.y-.288);
     chart+=scaleNote.z*(1-smoothstep(.031,.031+aa,diamond))*float3(1,.86,.60);
     float nodeHover=(_ChartPointer.z==1 && all(nearest==_ChartPointer.xy)) ? band(r,.184,.005,aa) : 0;
     float faceHover=(_ChartPointer.z==2+upper && all(base==_ChartPointer.xy)) ? .095*smoothstep(.13,.20,r) : 0;
     chart+=(nodeHover+faceHover)*float3(.94,.78,.54);
     float3 labelInk=lerp(float3(.44,.50,.64),float3(.96,.95,.88),held);
     chart+=letterBorder*float3(1,.42,.014);
     chart+=lettering*lerp(labelInk,float3(.98,.98,1),scaleNote.y);
     if (_ChartFaces.z + _ChartFaces.w > 0) {
         bool selected = _ChartFaces.z == 1+upper && all(base == _ChartFaces.xy);
         bool target = _ChartFaces.w == 1+upper && all(base == float2(0,-upper));
         float outline = 1-smoothstep(.026,.026+aa,seam);
         if (selected || target)
             chart += (target ? float3(.52,.80,1) : float3(.80,.71,.48)) * outline * smoothstep(.13,.20,r);
         // Cue the four vertices around the shared edge, including the departing third.
         float2 origin = _ChartFaces.w > 0 ? float2(0,0) : _ChartFaces.xy;
         float2 offsetNode = nearest-origin;
         if (abs(offsetNode.x)<=1 && abs(offsetNode.y)<=1) {
             int bit = 1<<pitch;
             float3 role = float3(0,0,0);
             if (((int)_ChartRoles.x & bit)!=0) role=float3(.16,.89,.61);
             if (((int)_ChartRoles.y & bit)!=0) role=float3(1,.39,.22);
             if (((int)_ChartRoles.z & bit)!=0) role=float3(.28,.64,1);
             chart += role*band(r,.156,.018,aa);
         }
     }
     dusk+=window*chart+haze*_Flock.x*float3(.05,.19,.24);
     return fixed4(dusk,1);
     #else
     float t=_Beat, disorder=1-_Harmony;
     float3 col=lerp(float3(.018,.015,.065),float3(.03,.075,.14),saturate(1-abs(d.y)));
     float3 notes=tex2D(_Notes,float2(.5+.5*d.x,0.5/6.0)).rgb;
     float strength=max(notes.r,max(notes.g,notes.b));
     float haze=saturate(1-abs(d.y-.3));
     col+=haze*haze*(.02+.04*_Harmony)*float3(.3,.8,1);
     col+=notes*haze*.12;
     for(int k=0;k<5;k++){
         float a=k*2.400;
         float x=dot(d.xz,float2(cos(a),sin(a)));
         float fold=4*x-t+k*.43;
         float ridge=-.32+.29*k+.17*sin(fold)+disorder*.09*sin(x*10+t+a);
         ridge+=.04*(_Motion.x*sin(fold-t)-_Motion.y*cos(fold+t)+_Motion.z*sin(2*fold)+_Motion.w*sin(fold)*cos(x*2+t));
         ridge+=.035*_Echo*cos(x*2+t+k*.3);
         // Higher curtains catch a widening pair of crests after the lower sky.
         float3 crest=tex2D(_Notes,float2(.5+.5*x,(1.5+k)/6.0)).rgb;
         float flare=max(crest.r,max(crest.g,crest.b));
         float h=d.y-ridge-strength*.11-flare*.08;
         float curtain=exp2(-abs(h)*(h>0?8:44));
         float folds=.65+.35*sin(x*36+t+2*sin(x*7+a));
         float3 hue=lerp(float3(.09,.86,.64),float3(.56,.20,.95),k*.25);
         col+=curtain*(crest*1.15+notes*(1.4+.4*folds)+folds*lerp(hue,float3(.82,.20,.31),disorder*disorder)*(.30+.65*_Harmony+.3*_Echo));
     }
     return fixed4(col,1);
     #endif
 }
 ENDCG
 } }
}
