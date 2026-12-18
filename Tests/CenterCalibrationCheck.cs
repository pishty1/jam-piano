using System;
using System.Collections.Generic;
using UnityEngine;

class CenterCalibrationCheck
{
    static PianoCenterCalibration.View Observe(float lean)
    {
        var origin=new Vector3(0,.54f,-.40f+lean);
        var f=(new Vector3(0,0,.07f)-origin).normalized;
        var right=Vector3.Cross(Vector3.up,f).normalized;
        var v=new PianoCameraView(1280,960,DateTime.UtcNow,origin,right,Vector3.Cross(f,right),f,
            new Vector2(-.65f,-.49f),new Vector2(.65f,.49f));
        var gaps=new List<Vector2>();var backs=new List<Vector2>();var black=new List<Vector2>();var highs=new List<Vector2>();
        for(int i=-10;i<11;i++){
            float x=(i-.5f)*.0235f;int degree=(i+14)%7;
            gaps.Add(v.Project(new Vector3(x,0,0)));
            if(degree==0 || degree==3)backs.Add(v.Project(new Vector3(x,0,.148f)));
            else {black.Add(v.Project(new Vector3(x-.0066f,0,.062f))); highs.Add(v.Project(new Vector3(x+.0066f,0,.062f)));}
        }
        return PianoCenterCalibration.Read(v,new KeyNetLayout.Result{Presence=1,FrontGaps=gaps.ToArray(),
            BackGaps=backs.ToArray(),BlackLow=black.ToArray(),BlackHigh=highs.ToArray()});
    }
    public static void Main()
    {
        var scan=new PianoCenterCalibration{First=Observe(0)};
        if(scan.Fit(Observe(.0001f),52,21)!=null)
            throw new Exception("Near-identical sight planes produced metric geometry");
        var placed=scan.Fit(Observe(.065f),52,21);
        if(placed==null)throw new Exception("Missing centre-only reconstruction");
        var expected=new Vector3(-23.5f*.0235f,0,0);
        if(Vector3.Distance(placed.Corners[0],expected)>.004f ||
           Vector3.Distance(placed.Corners[2],expected+new Vector3(52*.0235f,0,.148f))>.004f)
            throw new Exception("Incorrect pitch, octave, or depth: "+placed.Corners[0]);
        if(scan.CenterError(placed.Corners,52)>1)throw new Exception("Reference centre lost");
        var seeded=scan.InitialMap(placed);
        var key=Array.Find(seeded.Keys,k=>k.IsBlack);
        float measuredTip=key.Polygon[0].y*Vector3.Distance(placed.Corners[0],placed.Corners[3]);
        float measuredWidth=(key.Polygon[1].x-key.Polygon[0].x)*Vector3.Distance(placed.Corners[0],placed.Corners[1]);
        if(Math.Abs(measuredTip-.062f)>.001f || Math.Abs(measuredWidth-.0132f)>.0005f)
            throw new Exception("Initial black-key dimensions do not match the two views");
        var camera=scan.First.Camera;
        var blank=new Color32[camera.Width*camera.Height];
        var hidden=scan.Refine(new PianoCameraFrame(blank,camera),placed.Corners,52,out string status,out string prompt);
        if(hidden!=placed.Corners || prompt!="Look at the leftmost key." || !status.Contains("bass unchecked") || !status.Contains("treble unchecked"))
            throw new Exception("Empty frame verified or moved an end");
        var right=Vector3.right;
        var at=expected+new Vector3(.045f,.55f,-.4f);
        var look=(expected+new Vector3(.045f,0,.065f)-at).normalized;
        var endView=new PianoCameraView(640,480,DateTime.UtcNow,at,right,Vector3.Cross(look,right),look,
            new Vector2(-.35f,-.28f),new Vector2(.35f,.28f));
        var pixels=new Color32[640*480];
        for(int y=0;y<480;y++)for(int x=0;x<640;x++){
            var ray=endView.RayAt(new Vector2(x,y));var w=ray.GetPoint(-at.y/ray.direction.y);
            if(w.x>=expected.x && w.x<=expected.x+52*.0235f && w.z>=0 && w.z<=.148f)
                pixels[y*640+x]=new Color32(200,200,200,255);
        }
        scan.Refine(new PianoCameraFrame(pixels,endView),placed.Corners,52,out status,out prompt);
        if(prompt!="Look at the rightmost key." || !status.Contains("bass checked") || !status.Contains("treble unchecked"))
            throw new Exception("End evidence incorrect: "+status);
        var farView=new PianoCameraView(640,480,DateTime.UtcNow,at+Vector3.right*(52*.0235f-.09f),
            right,Vector3.Cross(look,right),look,new Vector2(-.35f,-.28f),new Vector2(.35f,.28f));
        for(int y=0;y<480;y++)for(int x=0;x<320;x++){
            int left=y*640+x, opposite=y*640+639-x;
            (pixels[left],pixels[opposite])=(pixels[opposite],pixels[left]);
        }
        scan.Refine(new PianoCameraFrame(pixels,farView),placed.Corners,52,out status,out prompt);
        if(prompt!=null)throw new Exception("Prompt persisted after both ends were seen: "+prompt);
        Console.WriteLine("Centre-only 88-key reconstruction passed, including unseen endpoints.");
    }
}
