using System;
using System.IO;
using UnityEngine;

class EdgeReviewCheck
{
    static void Main()
    {
        string dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        try
        {
            var review=new PianoEdgeReview(dir);
            var corners=new[]{Vector3.zero,Vector3.right,Vector3.right+Vector3.forward*.15f,Vector3.forward*.15f};
            string Send(string op,string edge,float y=0) => review.Apply(
                new PianoEdgeReview.Command{op=op,edge=edge,y=y},corners,points=>true);
            void Check(bool ok){if(!ok)throw new Exception("Edge review regression");}
            Check(Send("lock","right")==null && review.Focus==3);
            Check(Send("move","left",3)==null && review.Points[0].y==.003f);
            Check(review.Points[1]==corners[1] && review.Points[2]==corners[2]);
            Check(Send("move","all",1)!=null && review.Points[0].y==.003f);
            Check(Send("lock","left")==null && review.Complete);
            Check(Send("move","left",2)!=null);
            Check(Send("unlock","left")==null && !review.Complete);
            Check(Send("auto",null)==null && review.Points==null && review.Locks==0);
            Console.WriteLine("Confirmed edges survived live moves, rejected edits and relocking.");
        }
        finally {Directory.Delete(dir,true);}
    }
}
