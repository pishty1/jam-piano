using System;
using System.Collections.Generic;
using UnityEngine;

static partial class GeometricRegistrationCheck
{
    const int Count=36,W=1080,H=812;
    const float Width=.846f,Depth=.15f;
    static readonly Vector3 Center=new Vector3(.16f,.74f,.20f);
    static readonly Vector3 X=new Vector3(.98f,.014f,.16f).normalized;
    static readonly Vector3 Z=Vector3.ProjectOnPlane(new Vector3(-.16f,.023f,.98f),X).normalized;
    static readonly Vector3 Y=Vector3.Cross(Z,X).normalized;
    static Vector3 P(float x,float z,float y) => Center+X*x+Z*z+Y*y;
    static readonly Vector3[] Corners={P(-Width/2,-Depth/2,0),P(Width/2,-Depth/2,0),P(Width/2,Depth/2,0),P(-Width/2,Depth/2,0)};
    static readonly PianoSegmenter.Result Map=PianoSegmenter.Layout(Count,36);
    static readonly Vector3 Shift=X*.0057f+Z*.002f+Y*.0025f;
    static Quaternion Rotation(float deg,Vector3 axis){
        float angle=deg*(float)Math.PI/360,weight=(float)Math.Sin(angle);
        return new Quaternion(axis.x*weight,axis.y*weight,axis.z*weight,(float)Math.Cos(angle));
    }
    static readonly Quaternion Rotate=Rotation(.52f,Y)*Rotation(.18f,Z);
    static void Check(bool good,string msg){if(!good)throw new Exception(msg);}
    static Vector3 Truth(Vector3 world)=>Center+Shift+Rotate*(world-Center);

    static PianoCameraView View(float side,int step,float fieldScale=1)
    {
        var at=Center+side*X+.61f*Y-.48f*Z;
        var forward=(Center-at).normalized;var right=Vector3.Cross(Vector3.up,forward).normalized;
        return new PianoCameraView(W,H,new DateTime(2026,1,1).AddMilliseconds(100*step),at,right,Vector3.Cross(forward,right),forward,
            new Vector2(-.79f,-.59f)*fieldScale,new Vector2(.74f,.57f)*fieldScale);
    }
    static float[] Matrix(PianoCameraView eye,bool moved,float extra)
    {
        var r=Vector3.Cross(Vector3.up,eye.Forward).normalized;var d=-Vector3.Cross(eye.Forward,r);
        var matrix=new float[12];
        var cols=new[]{moved?Rotate*X:X,moved?Rotate*Z:Z,moved?Rotate*Y:Y,
            Center+(moved?Shift:Vector3.zero)+X*extra-eye.Origin};
        for(int i=0;i<4;i++){matrix[i]=Vector3.Dot(r,cols[i]);matrix[4+i]=Vector3.Dot(d,cols[i]);matrix[8+i]=Vector3.Dot(eye.Forward,cols[i]);}
        return matrix;
    }
    static float[] Lines(PianoCameraView eye,bool moved,int limit=Count,bool onlyGap=false,float extra=0,
        float overrideGap=0,float overrideLip=0,int omitKind=-1,Vector3? worldOffset=null,int start=0,
        PianoSegmenter.Result physicalMap=null)
    {
        var hits=new List<float>();int slot=0;
        foreach(var key in (physicalMap??Map).Keys)
        {
            if(key.IsBlack)continue;
            var verts=PianoKeySurface.Build(key,Width,Depth,0).Vertices;
            void Line(Vector3 a,Vector3 b,int kind,int index){
                Vector2 Pixel(Vector3 v){
                    var w=Corners[0]+X*v.x+Y*v.y+Z*v.z;w=(moved?Truth(w):w)+X*extra+(worldOffset??Vector3.zero);
                    var p=eye.Project(w);return new Vector2(p.x,H-1-p.y);
                }
                var pa=Pixel(a);var pb=Pixel(b);var tangent=(pb-pa).normalized;
                var normal=new Vector2(tangent.y,-tangent.x);
                var perpendicular=Pixel(a+(kind==0?Vector3.right:Vector3.forward)*.005f)-pa;
                if(Vector2.Dot(normal,perpendicular)<0)normal=-normal;
                float dx=kind==0?overrideGap:overrideLip;
                pa+=normal*dx;pb+=normal*dx;
                hits.Add(normal.x);hits.Add(normal.y);hits.Add(Vector2.Dot(normal,pa));
                hits.Add(pa.x);hits.Add(pa.y);hits.Add(pb.x);hits.Add(pb.y);
                hits.Add(eye.Contains(pa)&&eye.Contains(pb) && index>=start && index<limit && kind!=omitKind && !(kind==1&&onlyGap)?.96f:0);
            }
            Line(verts[0],verts[1],1,slot);
            if(++slot<Count){
                var a=verts[1];var b=verts[2];float span=Mathf.Min(.95f,.42f*Depth/(b.z-a.z));
                Line(Vector3.Lerp(a,b,.035f*span),Vector3.Lerp(a,b,span),0,slot);
            }
        }
        return hits.ToArray();
    }
    static bool Feed(PianoGeometricRegistration fit,PianoCameraView v,bool pose,bool pixels,out Vector3[] accepted,bool end=false,float extra=0,bool partial=false)
    {
        return fit.ObserveSolution(v,new PianoGeometricRegistration.Lens(v),partial?null:Matrix(v,pose,extra),
            Lines(v,pixels,end?4:Count,partial,extra),out accepted);
    }
    // Render the production three-dimensional keys, including the solid front wall
    // of each raised black key, into opaque bottom-up camera pixels for native CV.
    static PianoCameraFrame Render(PianoCameraView view,Vector3? offset=null,bool blackAtSeed=false, PianoSegmenter.Result physicalMap=null)
    {
        var image=new Color32[W*H];var depth=new float[image.Length];
        for(int i=0;i<image.Length;i++){image[i]=new Color32(52,52,52,255);depth[i]=float.PositiveInfinity;}
        float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
        foreach(var key in (physicalMap ?? Map).Keys)
        {
            var mesh=PianoKeySurface.Build(key,Width,Depth,0);
            var pixels=new Vector2[mesh.SolidVertices];var inverse=new float[pixels.Length];
            for(int i=0;i<pixels.Length;i++){
                var l=mesh.Vertices[i];var original=Corners[0]+X*l.x+Y*l.y+Z*l.z;
                var w=blackAtSeed&&key.IsBlack?original:offset.HasValue?original+offset.Value:Truth(original);
                pixels[i]=view.Project(w);inverse[i]=1/Vector3.Dot(w-view.Origin,view.Forward);
            }
            for(int j=0;j<mesh.SolidIndices;j+=3){
                int i0=mesh.Indices[j],i1=mesh.Indices[j+1],i2=mesh.Indices[j+2];
                var a=pixels[i0];var v1=pixels[i1]-a;var v2=pixels[i2]-a;
                float det=Cross(v1,v2);if(Math.Abs(det)<1e-6)continue;
                int lx=Math.Max(0,(int)Math.Floor(Math.Min(a.x,Math.Min(pixels[i1].x,pixels[i2].x))));
                int ly=Math.Max(0,(int)Math.Floor(Math.Min(a.y,Math.Min(pixels[i1].y,pixels[i2].y))));
                int hx=Math.Min(W-1,(int)Math.Ceiling(Math.Max(a.x,Math.Max(pixels[i1].x,pixels[i2].x))));
                int hy=Math.Min(H-1,(int)Math.Ceiling(Math.Max(a.y,Math.Max(pixels[i1].y,pixels[i2].y))));
                byte value=key.IsBlack?(byte)(i0<4?34:22):(byte)(i0<key.Polygon.Length?215+key.Midi%3:75);
                for(int y=ly;y<=hy;y++)for(int x=lx;x<=hx;x++){
                    var delta=new Vector2(x-a.x,y-a.y);float b=Cross(delta,v2)/det,c=Cross(v1,delta)/det;
                    if(b<0||c<0||b+c>1)continue;
                    float z=1/((1-b-c)*inverse[i0]+b*inverse[i1]+c*inverse[i2]);int index=y*W+x;
                    if(z>=depth[index])continue;depth[index]=z;image[index]=new Color32(value,value,value,255);
                }
            }
        }
        // Real neighbouring key tops have a dark join. Rasterize the independently known
        // physical seam on exposed whites; coloured triangles above the plane occlude it.
        var normal=offset.HasValue?Y:Rotate*Y;var side=offset.HasValue?X:Rotate*X;var rear=offset.HasValue?Z:Rotate*Z;
        var basePoint=offset.HasValue?Corners[0]+offset.Value:Truth(Corners[0]);
        for(int y=0;y<H;y++)for(int x=0;x<W;x++){
            int i=y*W+x;if(image[i].r<200)continue;
            var ray=view.RayAt(new Vector2(x,y));
            float t=Vector3.Dot(basePoint-ray.origin,normal)/Vector3.Dot(ray.direction,normal);
            var p=ray.GetPoint(t)-basePoint;float pitch=Width/Count;
            float s=Vector3.Dot(p,side)/pitch;int seam=Mathf.RoundToInt(s);
            if(seam>0 && seam<Count && Math.Abs(s-seam)<.029f && Vector3.Dot(p,rear)<.45f*Depth)
                image[i]=new Color32(43,43,43,255);
        }
        return new PianoCameraFrame(image,view);
    }
    static void NativeImages()
    {
        var fit=new PianoGeometricRegistration(Corners,Map);
        float[] sides={-.28f,-.04f,.23f,-.18f,.11f,.38f,-.39f,.04f};Vector3[] result=null;
        for(int i=0;i<sides.Length;i++)
        {
            var view=View(sides[i],i,1.15f);var frame=Render(view);
            if(fit.Observe(frame,out result))break;
        }
        Check(result!=null && fit.Verified,"Production pixel-to-pose path did not verify a placement: "+fit.Status+"; positions "+fit.IndependentViews);
        float before=0,after=0;for(int i=0;i<4;i++){before+=(Corners[i]-Truth(Corners[i])).sqrMagnitude;after+=(result[i]-Truth(Corners[i])).sqrMagnitude;}
        before=1000*(float)Math.Sqrt(before/4);after=1000*(float)Math.Sqrt(after/4);
        Check(after<.78f*before,"Native image data failed to improve known physical registration");
        Console.WriteLine($"Production C# -> native CV -> withheld camera: 4-corner RMS {before:F2} -> {after:F2} mm, held-out line P75 {fit.ResidualPixels:F2} px, lateral-only={fit.LateralOnly}.");
    }
    // Offset the physical keyboard from its displayed seed so the camera at the
    // center measures 9 px across the keys and 11 px toward the back at its front rim.
    static Vector3 PhotoOffset(PianoCameraView v)
    {
        var w=(Corners[0]+Corners[1])*.5f;
        Vector2 side=v.Project(w+X*.001f)-v.Project(w);
        Vector2 rear=v.Project(w+Z*.001f)-v.Project(w);
        var gapN=new Vector2(rear.y,-rear.x).normalized;
        var lipN=new Vector2(-side.y,side.x).normalized;
        if(Vector2.Dot(side,gapN)<0)gapN=-gapN;if(Vector2.Dot(rear,lipN)<0)lipN=-lipN;
        return X*(-.009f/Vector2.Dot(side,gapN))+Z*(.011f/Vector2.Dot(rear,lipN));
    }

    static void WhiteChecks(bool native)
    {
        float zoom=native?.59f:1;var a=View(-.19f,0,zoom);var b=View(.00f,4,zoom);var c=View(.22f,8,zoom);var shift=PhotoOffset(b);
        bool Observe(PianoGeometricRegistration r,PianoCameraView v,float[] rows,out Vector3[] result)=>
            r.ObserveSolution(v,new PianoGeometricRegistration.Lens(v),Matrix(v,false,0),rows,out result);
        var fit=new PianoGeometricRegistration(Corners,Map);
        bool Run(PianoCameraView v,out Vector3[] updated) => native?fit.Observe(Render(v,shift,true),out updated):
            Observe(fit,v,Lines(v,false,worldOffset:shift),out updated);
        Check(!Run(a,out _)&&!Run(b,out _),"Training images leaked into the verdict");
        float gaps=fit.WhiteGapResidualPixels,lip=fit.WhiteLipResidualPixels;
        bool ok=Run(c,out var moved);
        if(native&&!ok){
            // The high-angle lens crops some front-rim slots. Give the worker actual
            // disjoint, wider views with both ends visible before expecting a global fit.
            int t=12;
            foreach(float side in new[]{-.26f,.08f,.32f,-.14f,.18f,-.30f,.02f,.24f}){
                if(Run(View(side,t,.85f),out moved)){ok=true;break;}t+=4;
            }
        }
        Check(ok&&fit.Verified&&!fit.InViewOnly,$"Reported 9/11 px white displacement was missed despite black keys at the seed: {fit.Status} gaps {fit.WhiteGapCount} ({fit.WhiteGapResidualPixels:F2}) lips {fit.WhiteLipCount} ({fit.WhiteLipResidualPixels:F2})");
        float rms=0;for(int i=0;i<4;i++)rms+=(moved[i]-Corners[i]-shift).sqrMagnitude;
        rms=1000*Mathf.Sqrt(rms/4);
        Check(rms<(native?3.3f:.25f) && fit.WhiteGapResidualPixels<2.5f && fit.WhiteLipResidualPixels<2.5f,
            "Biased black raised keys overwhelmed one of the independently tested white families");
        Console.WriteLine($"{(native?"Native pixels":"White line fixture")}, black keys biased: gap P75 {gaps:F2} -> {fit.WhiteGapResidualPixels:F2} px, lip P75 {lip:F2} -> {fit.WhiteLipResidualPixels:F2} px, corner RMS {1000*shift.magnitude:F2} -> {rms:F2} mm.");
        if(native)return;

        // Repeated strong contrary evidence must revoke last session's green status.
        for(int i=0;i<5;i++){var v=View(.22f,20+4*i);Observe(fit,v,Lines(v,false),out _);}
        Check(!fit.Verified && fit.VerificationCount==1 && fit.WhiteGapResidualPixels>3,"Persistent visible disagreement left a stale verified state");
        var wrongLip=new PianoGeometricRegistration(Corners,Map);
        Observe(wrongLip,a,Lines(a,false),out _);Observe(wrongLip,b,Lines(b,false),out _);
        Observe(wrongLip,c,Lines(c,false,overrideLip:11),out _);
        Check(!wrongLip.Verified && wrongLip.WhiteLipResidualPixels>8 && wrongLip.WhiteGapResidualPixels<1,
            "Aligned seams masked an independently failed white front rim");
        var wrongGap=new PianoGeometricRegistration(Corners,Map);
        Observe(wrongGap,a,Lines(a,false),out _);Observe(wrongGap,b,Lines(b,false),out _);
        Observe(wrongGap,c,Lines(c,false,overrideGap:9),out _);
        Check(!wrongGap.Verified && wrongGap.WhiteGapResidualPixels>8 && wrongGap.WhiteLipResidualPixels<1,
            "An aligned white rim masked a shifted seam grid");
        var local=new PianoGeometricRegistration(Corners,Map);
        foreach(var v in new[]{a,b,c})Observe(local,v,Lines(v,false,limit:21,start:12,worldOffset:shift),out _);
        Check(!local.Verified && local.LocalWhiteEdges.Length>0,"One misplaced octave should yield only local correction evidence");
        var noOverlap=new PianoGeometricRegistration(Corners,Map);
        Observe(noOverlap,a,Lines(a,false,limit:16),out _);Observe(noOverlap,b,Lines(b,false,start:21),out _);
        Observe(noOverlap,c,Lines(c,false),out _);
        Check(!noOverlap.Verified,"Disjoint training ends were mistaken for common regional evidence");
        var noEdges=new PianoGeometricRegistration(Corners,Map);
        foreach(var v in new[]{a,b,c})Observe(noEdges,v,new float[(2*Count-1)*8],out _);
        Check(!noEdges.Verified && noEdges.WhiteGapCount==0 && noEdges.WhiteLipCount==0,"A black-only fit passed white validation");
        // Resume near the old 0.40-pitch boundary and allow a small, corroborated
        // continuation, while the absolute seed still prohibits a full-key relabel.
        float pitch=Width/Count;
        var restore=Array.ConvertAll(Corners,k=>k+.36f*pitch*X);
        var continued=new PianoGeometricRegistration(Corners,Map,restore);
        Vector3[] changed=null;
        foreach(var v in new[]{a,b,c})Observe(continued,v,Lines(v,false,worldOffset:.65f*pitch*X),out changed);
        Check(continued.Verified && changed!=null && (changed[0]-Corners[0]-.65f*pitch*X).magnitude<.0003f,
            "Safe verified drift from a restored placement froze at the old absolute boundary");
    }
    static void SeatedChecks(bool native)
    {
        var init=View(0,0,.62f);var plane=PhotoOffset(init);
        bool Send(PianoGeometricRegistration reg,PianoCameraView v,float[] rows,out Vector3[] result,float blackOffset=0)=>
            reg.ObserveSolution(v,new PianoGeometricRegistration.Lens(v),Matrix(v,false,blackOffset),rows,out result);
        foreach(int omitted in native?new[]{-1}:new[]{1,0,-1})
        {
            var reg=new PianoGeometricRegistration(Corners,Map);var updates=new List<PianoWhiteEdgeAdjustment>();
            for(int i=0;i<7;i++){
                var v=View(0,3*i,.62f);bool blank=i==1||i==3;Vector3[] result;
                var rows=blank?new float[(2*Count-1)*8]:Lines(v,false,worldOffset:plane,start:10,limit:20,omitKind:omitted);
                bool published=native?reg.Observe(Render(v,plane,true),out result):Send(reg,v,rows,out result);
                Check(!published && result==null && !reg.Verified,"A seated exposure moved or verified the entire board");
                if(i<(native?2:4))Check(reg.LocalWhiteEdges.Length==0,"One exposure or stale blank triggered a local move");
                updates.AddRange(reg.LocalWhiteEdges);
            }
            Check(updates.Count>=5,"Repeated support did not reach local shape fitter");
            foreach(var e in updates){
                if(!native)Check(e.Slot>=10 && e.Slot<20 && e.Kind!=omitted,"Local sensor issued a move on an unseen edge");
                if(e.Metres!=0)Check(e.Kind==0?e.Metres<0:e.Metres>0,"Incorrect physical correction direction");
            }
            float Mean(int kind){
                var vals=updates.FindAll(e=>e.Kind==kind && e.Metres!=0);
                float sum=0;foreach(var e in vals)sum+=e.Metres;return sum/Math.Max(1,vals.Count);
            }
            if(omitted!=0)Check(Mathf.Abs(Mean(0)-Vector3.Dot(plane,X))<.0016f,"Incorrect local lateral metric scale");
            if(omitted!=1)Check(Mathf.Abs(Mean(1)-Vector3.Dot(plane,Z))<.0018f,"Incorrect local depth metric scale");
            Console.WriteLine($"{(native?"Native seated RGB":"Seated observations")}: regional offsets {Mean(0)*1000:F2} mm for seams, {Mean(1)*1000:F2} mm for lips. Rigid movement zero.");
            if(native)continue;
            float[] views={-.22f,0,.25f,-.32f,.15f};
            for(int i=0;i<views.Length&&!reg.Verified;i++){
                var v=View(views[i],100+i*4,1);Send(reg,v,Lines(v,false,worldOffset:plane),out _);
            }
            Check(reg.Verified&&reg.VerificationCount==1,"Local evidence prevented subsequent independent broad verification");
        }
        if(native)
        {
            var blocked=new PianoGeometricRegistration(Corners,Map);
            var partial=new PianoGeometricRegistration(Corners,Map);
            var all=new bool[Count+1];var masked=new bool[Count+1];
            for(int i=0;i<=Count;i++){all[i]=true;masked[i]=i<Count/2;}
            for(int i=0;i<9;i++){
                var v=View(0,i*3,.62f);var image=Render(v,plane,true);
                Check(!blocked.Observe(image,out _,all) && blocked.WhiteGapCount==0 && blocked.WhiteLipCount==0,
                    "Held-note slots reached the rigid registration");
                partial.Observe(image,out _,masked);
                Check(partial.WhiteGapCount<=Count/2+1 && partial.WhiteLipCount<=Count/2+1,
                    "Held notes influenced the count of observed edges");
            }
            Check(partial.LiveUpdateCount>0&&!partial.Verified,"Unplayed keys could not guide a provisional correction while other keys were held");
            Console.WriteLine("Native held-note mask excluded every played slot. Remaining stationary keys still produced a provisional correction.");
            return;
        }
        var stale=new PianoGeometricRegistration(Corners,Map);var occlusion=new PianoGeometricRegistration(Corners,Map);
        var wrongRegister=new PianoGeometricRegistration(Corners,Map);var heldout=new PianoGeometricRegistration(Corners,Map);
        var inconsistent=new PianoGeometricRegistration(Corners,Map);var sleeping=new PianoGeometricRegistration(Corners,Map);
        for(int i=0;i<14;i++){
            var v=View(0,i*3,.62f);var delayed=View(0,i*40,.62f);
            var gap=Lines(v,false,worldOffset:plane,start:10,limit:20,omitKind:1);
            Send(stale,init,gap,out _);Send(wrongRegister,v,gap,out _,7*Width/Count);
            Send(sleeping,delayed,Lines(delayed,false,worldOffset:plane,start:10,limit:20,omitKind:1),out _);
            Send(occlusion,v,Lines(v,false,worldOffset:plane,start:10,limit:14,omitKind:1),out _);
            Send(inconsistent,v,Lines(v,false,worldOffset:i%2==0?plane:-plane,start:10,limit:20,omitKind:1),out _);
            var conflict=(float[])gap.Clone();var clean=Lines(v,false,start:10,limit:20,omitKind:1);
            // Every other physical gap is withheld. Fitting slots want a move, but
            // real interleaved independent slots already match the existing placement.
            for(int slot=11;slot<20;slot+=2){int row=2*(slot-1)+1;Array.Copy(clean,row*8,conflict,row*8,8);}
            Send(heldout,v,conflict,out _);
        }
        foreach(var r in new[]{stale,occlusion,wrongRegister,heldout,inconsistent,sleeping})
            Check(r.LiveUpdateCount==0&&!r.Verified,"Duplicate, sparse, ambiguous, contradictory, stale or held-out-negative data moved the keyboard");
    }
    static void RegionalChecks()
    {
        bool Observe(PianoGeometricRegistration r,float side,int t,int start,int limit,float offset,out Vector3[] points){
            var v=View(side,t);return r.ObserveSolution(v,new PianoGeometricRegistration.Lens(v),null,
                Lines(v,false,start:start,limit:limit,worldOffset:X*offset),out points);
        }
        // Opposite reaches disagree about the direction of the local seam offsets.
        // Three mobile viewpoints inspecting just one end still must not move the other.
        var reg=new PianoGeometricRegistration(Corners,Map);int left=0,right=0;
        for(int cycle=0;cycle<5;cycle++)for(int end=0;end<2;end++)for(int i=0;i<3;i++){
            int t=30*cycle+15*end+3*i;int first=end==0?2:24;
            float side=(end==0?-.18f:.18f)+.13f*(i-1),delta=end==0?.0045f:-.005f;
            Check(!Observe(reg,side,t,first,first+9,delta,out var moved) && moved==null,"One end dragged all four corners");
            foreach(var e in reg.LocalWhiteEdges)if(e.Kind==0&&Mathf.Abs(e.Metres)>.002f){
                Check(e.Slot>=first && e.Slot<first+9 && e.Metres*delta>0,"Seam residual crossed sides or changed sign");
                if(end==0)left++;else right++;
            }
        }
        Check(left>0&&right>0,"Alternating views failed to supply local support at each end");
        // The first read confirms the low end at a distinct sightline. A later broad fit
        // sees 29 of 36 slots but omits exactly that region, even after a verification,
        // a long inactive interval, a disjoint key shape revision and a scanner restart.
        var protectedBoard=new PianoGeometricRegistration(Corners,Map);
        foreach(var side in new[]{-.39f,-.23f,-.07f})Observe(protectedBoard,side,20+(int)((side+.4f)*30),3,9,0,out _);
        Check(protectedBoard.Verified&&protectedBoard.InViewOnly,"A well-aligned local region could not be checked independently");
        var adjusted=PianoSegmenter.Layout(Count,36);int index=0;
        foreach(var key in adjusted.Keys)if(!key.IsBlack && index++==Count-3){key.Polygon[0].y+=.003f/Depth;key.Polygon[1].y+=.003f/Depth;}
        protectedBoard.UpdateModel(adjusted);
        var restarted=new PianoGeometricRegistration(Corners,adjusted);restarted.CopyProtectionFrom(protectedBoard);
        var unprotected=new PianoGeometricRegistration(Corners,adjusted);
        bool SparseBroad(PianoGeometricRegistration r,float side,int t){
            var v=View(side,t);
            var rows=Lines(v,false,worldOffset:X*.0055f);
            for(int slot=3;slot<9;slot++){
                rows[8*(2*slot)+7]=0;rows[8*(2*slot-1)+7]=0;
            }
            return r.ObserveSolution(v,new PianoGeometricRegistration.Lens(v),null,rows,out _);
        }
        bool blockedMove=false,controlMove=false;
        int step=680;
        foreach(var side in new[]{-.22f,0,.25f,-.15f,.15f}){
            blockedMove|=SparseBroad(restarted,side,step);
            controlMove|=SparseBroad(unprotected,side,step);step+=3;
        }
        Check(!blockedMove && controlMove,"Separate guard did not protect the unseen left end after verification, shape revision and scanner restart");
        Console.WriteLine($"Alternating opposite offsets produced {left} lower and {right} upper seam readings with zero corner moves; remembered low keys vetoed an otherwise accepted broad fit.");
    }

    public static void Main(string[] args)
    {
        var fit=new PianoGeometricRegistration(Corners,Map);var a=View(-.23f,0);var b=View(.01f,1);var c=View(.28f,2);
        var seedMatrix=new float[12];fit.SeedMatrix(a,seedMatrix);var expected=Matrix(a,false,0);
        for(int i=0;i<12;i++)Check(Mathf.Abs(seedMatrix[i]-expected[i])<1e-5f,"World/OpenCV seed basis or sign mismatch");
        var lens=new PianoGeometricRegistration.Lens(a);
        foreach(var p in Corners){
            var q=lens.ToCamera(p-a.Origin);var projected=a.Project(p);
            Check(Math.Abs(lens.Cx+lens.Fx*q.x/q.z-projected.x)<.001 &&
                Math.Abs(lens.Cy+lens.Fy*q.y/q.z-(H-1-projected.y))<.001,"Optical center or vertical image orientation mismatch");
            Check((lens.ToWorld(q)+a.Origin-p).magnitude<1e-5f,"Camera/world inverse mismatch");
        }
        Check(!Feed(fit,a,true,true,out _) && !Feed(fit,b,true,true,out _),"Training exposures validated their own pose");
        Check(Feed(fit,c,true,true,out var corrected)&&fit.Verified&&fit.IndependentViews>=3,"Three-position pose failed verification");
        for(int i=0;i<4;i++)Check((corrected[i]-Truth(Corners[i])).magnitude<.00003f,"Wrong world-space accepted pose");
        Check(!Feed(fit,c,true,true,out _),"A verified map reapplied its change");
        var nextA=View(-.23f,10);var nextB=View(.01f,11);var nextC=View(.28f,12);
        Feed(fit,nextA,false,false,out _);Feed(fit,nextB,false,false,out _);
        Check(Feed(fit,nextC,false,false,out var restored) && (restored[1]-Corners[1]).magnitude<.00003f,"A later independent batch did not recover drift");
        var resumed=new PianoGeometricRegistration(Corners,Map,corrected);
        Feed(resumed,a,false,false,out _);Feed(resumed,b,false,false,out _);
        Check(Feed(resumed,c,false,false,out var recovered) && (recovered[2]-Corners[2]).magnitude<.00003f,"Reloaded placement compared against the wrong pose");
        var constrained=new PianoGeometricRegistration(Corners,Map);
        Feed(constrained,a,false,true,out _,partial:true);Feed(constrained,b,false,true,out _,partial:true);
        Check(!Feed(constrained,c,false,true,out _,partial:true)&&!constrained.Verified,"White gaps without a front lip incorrectly passed");
        var stable=new PianoGeometricRegistration(Corners,Map);
        Feed(stable,a,false,false,out _);Feed(stable,b,false,false,out _);
        Check(Feed(stable,c,false,false,out var identity)&&(identity[0]-Corners[0]).magnitude<1e-5f,"Corroborated seed moved");
        var repeat=new PianoGeometricRegistration(Corners,Map);var end=new PianoGeometricRegistration(Corners,Map);
        var octave=new PianoGeometricRegistration(Corners,Map);var contradiction=new PianoGeometricRegistration(Corners,Map);
        for(int i=0;i<12;i++){
            var stereo=View(i%2==0?-.032f:.032f,i);Feed(repeat,stereo,true,true,out _);
            var different=View(-.45f+.078f*i,i);Feed(end,different,true,true,out _,true);
            Feed(octave,different,true,true,out _,false,Width/Count*(i%2==0?1:7));
        }
        Feed(contradiction,a,true,true,out _);Feed(contradiction,b,true,true,out _);Feed(contradiction,c,false,false,out _);
        Check(!repeat.Verified && !end.Verified && !octave.Verified && !contradiction.Verified,"Stereo, narrow crop, shifted register or disagreeing held-out pixels passed");
        var expired=new PianoGeometricRegistration(Corners,Map);
        Feed(expired,a,true,true,out _);Feed(expired,b,true,true,out _);
        Check(!Feed(expired,View(.28f,700),true,true,out _) && !expired.Verified,"A stale batch certified a new observation after the camera slept");
        WhiteChecks(false);SeatedChecks(false);RegionalChecks();
        if(Array.IndexOf(args,"--native")>=0){NativeImages();WhiteChecks(true);SeatedChecks(true);}
        Console.WriteLine($"Three independent views recovered 4 tilted keyboard corners with {fit.ResidualPixels:F4} px held-out residual. Stereo, one-end, key/octave ambiguity and held-out negatives passed.");
    }
}
