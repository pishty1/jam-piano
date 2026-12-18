using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

// The student predicts silhouettes in rectified strips. Its coordinates describe
// camera rays through the white plane, including the parallax of raised black keys.
internal sealed class PianoKeyMasks : IDisposable
{
    [DllImport("jam_keynet")] static extern IntPtr jam_keynet_open(byte[] model,int length,StringBuilder error,int capacity);
    [DllImport("jam_keynet")] static extern void jam_keynet_close(IntPtr net);
    [DllImport("jam_keynet")] static extern int jam_piano_key_mask_image(IntPtr net,IntPtr pixels,int width,int height,
        float[] matrix,float[] centers,sbyte[] priors,byte[] black,int keys,[Out] float[] features,[Out] byte[] ids,int maskWidth,int maskHeight,StringBuilder error,int capacity);
    [DllImport("jam_keynet")] static extern int jam_raw_key_mask_image(IntPtr net,IntPtr pixels,int width,int height,
        float[] matrix,float[] centers,sbyte[] priors,byte[] black,int keys,[Out] float[] features,[Out] byte[] ids,int maskWidth,int maskHeight,StringBuilder error,int capacity);
    readonly byte[] weights, black;
    readonly float[] centers, features;
    readonly sbyte[] priors;
    readonly int[] whiteKeys;
    readonly float[] matrix = new float[9];
    byte[] fittingIds,exposureIds;
    DateTime maskTime;
    IntPtr session;
    bool failed;
    internal KeyNetKeyMap.Board Board { get; private set; }
    internal byte[] ExposureIds => exposureIds;
    internal int Count => whiteKeys.Length;
    internal int Seen { get; private set; }
    internal float Edge(int key,int feature) => features[3*key+feature];

    internal PianoKeyMasks(byte[] weights,PianoSegmenter.Result map)
    {
        this.weights=weights;
        int n=map.Keys.Length;
        centers=new float[n];black=new byte[n];features=new float[3*n];priors=new sbyte[48*80*n];
        whiteKeys=new int[Array.FindAll(map.Keys,k=>!k.IsBlack).Length];
        int slot=0;
        for(int i=0;i<n;i++)
        {
            if(map.Keys[i].IsBlack)
            {
                int pc=map.Keys[i].Midi%12;
                centers[i]=slot+(pc==1 || pc==6 ? -.09f : pc==3 || pc==10 ? .09f : 0);
                black[i]=1;
            }
            else { whiteKeys[slot]=i; centers[i]=slot++ + .5f; }
        }
        for(int i=0;i<n;i++)for(int y=0;y<80;y++)for(int x=0;x<48;x++)
        {
            float offset=(x-23.5f)/20, z=.5f-(y-39.5f)/60, pos=centers[i]+offset;
            bool inside=z>=0 && z<=1;
            if(black[i]!=0) inside &= Mathf.Abs(offset)<=.28f && z>=.36f;
            else
            {
                inside &= offset>=-.5f && offset<.5f;
                if(z>=.36f && ((i>0 && black[i-1]!=0 && Mathf.Abs(pos-centers[i-1])<=.28f) ||
                    (i+1<n && black[i+1]!=0 && Mathf.Abs(pos-centers[i+1])<=.28f))) inside=false;
            }
            if(inside)priors[i*3840+y*48+x]=(sbyte)(black[i]!=0?-1:1);
        }
    }

    // Recenter the trained patches after geometry changes. Their canonical templates
    // stay in patch coordinates; the camera supplies the actual visible silhouettes.
    internal void UseSpan(PianoSegmenter.Result map)
    {
        for(int s=0;s<Count;s++)
        {
            int index=whiteKeys[s];
            var p=map.Keys[index].Polygon;
            centers[index]=.5f*(p[0].x+p[1].x)*Count;
            if(index>0 && black[index-1]!=0)
            {
                int pc=map.Keys[index-1].Midi%12;
                float inset=pc==1 || pc==6 ? -.09f : pc==3 || pc==10 ? .09f : 0f;
                centers[index-1]=p[0].x*Count+inset;
            }
        }
    }

    // Native median_edge samples the front across patch columns 19..29 (middle column 24).
    // Use that same part of the key when a wrong length also projects the nose sideways.
    internal bool TryFrontSample(int index,Vector3 a,Vector3 b,out float along,out float depth)
    {
        along=0;
        depth=Edge(index,2);
        if(float.IsNaN(depth))return false;
        float left=Board.UV(a).x*Count, right=Board.UV(b).x*Count;
        if(right-left<.15f)return false;
        along=(centers[index]+.025f-left)/(right-left);
        return along>=-.10f && along<=1.10f;
    }

    // Walk the predicted silhouette on the same camera ray strip used by the edge fitter.
    // Only an interior run of this note next to a run outside it can guide a side.
    internal bool TrySideGuide(PianoCameraFrame frame,int index,int side,Vector3 point,out float guide)
    {
        guide=0;
        if(exposureIds==null || maskTime!=frame.Timestamp)return false;
        var across=Board.Across.normalized;
        float pitch=Board.Across.magnitude/Count;
        var center=frame.Project(point);
        float pixelsPerMetre=(frame.Project(point+across*.002f)-center).magnitude/.002f;
        if(!(pixelsPerMetre>0))return false;
        float radius=pitch*.48f;
        int steps=Mathf.Clamp(Mathf.CeilToInt(radius*pixelsPerMetre),8,48);
        float stride=radius/steps, outside=0,inside=0,start=0;
        bool found=false;
        int towardsCenter=side==0?1:-1;
        for(int j=-steps;j<=steps;j++)
        {
            float distance=j*stride;
            var pixel=frame.Project(point+across*(distance*towardsCenter));
            if(!frame.View.Contains(pixel))return false;
            int x=Mathf.Clamp((int)((pixel.x+.5f)*PreviewWidth/frame.Width),0,PreviewWidth-1);
            int y=Mathf.Clamp((int)((pixel.y+.5f)*PreviewHeight/frame.Height),0,PreviewHeight-1);
            if(exposureIds[y*PreviewWidth+x]!=index+1)
            {
                if(inside>0)outside=0;
                inside=0;outside+=stride;
                continue;
            }
            if(inside==0)start=distance-stride*.5f;
            inside+=stride;
            if(inside<.08f*pitch || outside<.06f*pitch)continue;
            float candidate=start*towardsCenter;
            if(found && Mathf.Abs(guide-candidate)>.10f*pitch)return false;
            guide=candidate;found=true;
        }
        return found;
    }

    internal const int PreviewWidth=640, PreviewHeight=480;
    internal bool Measure(PianoCameraFrame frame,Vector3[] corners,byte[] ids=null,bool raw=false)
    {
        Seen=0;
        exposureIds=null;
        if(failed || weights==null || centers.Length>88) return false;
        if(ids!=null && ids.Length!=PreviewWidth*PreviewHeight)throw new ArgumentException("Invalid mask image",nameof(ids));
        if(ids==null)
        {
            fittingIds??=new byte[PreviewWidth*PreviewHeight];
            ids=fittingIds;
        }
        var board=new KeyNetKeyMap.Board { Origin=corners[0],Across=corners[1]-corners[0],Depth=corners[3]-corners[0] };
        board.Normal=Vector3.Cross(board.Depth,board.Across).normalized;
        Board=board;
        Vector3 origin=frame.View.HomogeneousPixel(board.Origin);
        Vector3 x=frame.View.HomogeneousPixel(board.Origin+board.Across/Count)-origin;
        Vector3 z=frame.View.HomogeneousPixel(board.Origin+board.Depth)-origin;
        for(int i=0;i<3;i++){matrix[3*i]=x[i];matrix[3*i+1]=z[i];matrix[3*i+2]=origin[i];}
        var pin=GCHandle.Alloc(frame.Pixels,GCHandleType.Pinned);
        try
        {
            var error=new StringBuilder(512);
            if(session==IntPtr.Zero)session=jam_keynet_open(weights,weights.Length,error,error.Capacity);
            int result=session==IntPtr.Zero?0:raw?jam_raw_key_mask_image(session,pin.AddrOfPinnedObject(),frame.Width,
                frame.Height,matrix,centers,priors,black,centers.Length,features,ids,PreviewWidth,PreviewHeight,error,error.Capacity):jam_piano_key_mask_image(session,pin.AddrOfPinnedObject(),frame.Width,
                frame.Height,matrix,centers,priors,black,centers.Length,features,ids,PreviewWidth,PreviewHeight,error,error.Capacity);
            if(result==0)throw new InvalidOperationException(error.ToString());
            Seen=result-1;
            exposureIds=ids;maskTime=frame.Timestamp;
            return Seen>0;
        }
        catch(Exception e){failed=true;Debug.LogWarning("Jam Piano per-key masks unavailable: "+e.Message);return false;}
        finally {pin.Free();}
    }

    // Preserve the native white seam estimate when the student abstains. A visible
    // note that disagrees with the neural edge disqualifies that extra TEED vote.
    internal bool AgreesWithWhite(int kind,int slot,Vector3 world)
    {
        Vector2 uv=Board.UV(world);
        if(kind==1)
        {
            float front=Edge(whiteKeys[slot],2);
            return float.IsNaN(front) || Mathf.Abs(front-uv.y)*Board.Depth.magnitude<=.0045f;
        }
        float left=Edge(whiteKeys[slot-1],1),right=Edge(whiteKeys[slot],0);
        return (float.IsNaN(left) || Mathf.Abs(left-uv.x*Count)<.18f) &&
               (float.IsNaN(right) || Mathf.Abs(right-uv.x*Count)<.18f);
    }

    public void Dispose(){if(session!=IntPtr.Zero)jam_keynet_close(session);session=IntPtr.Zero;}
}
