using UnityEngine;

// The two folded wings keep their dihedral as the glider banks along the path.
internal sealed class PianoFlightGlider
{
    private static readonly Vector3 nose = new(0,.045f,.68f);
    private static readonly Vector3 notch = new(.081f,.025f,-.275f);
    private static readonly Vector3 tip = new(.73f,.060f,-.45f);
    private static readonly Vector3 crease = (nose-notch).normalized;
    private readonly Transform body;
    private const float FoldAngle=12f;
    private readonly Mesh bodyMesh,wingMesh;

    internal PianoFlightGlider(Transform parent,Material material)
    {
        var hull = new FlightMesh("Folded paper fuselage");
        var tail = new Vector3(0,.105f,-.39f);
        var keel = new Vector3(0,-.095f,-.49f);
        for(int i=0;i<2;i++)
        {
            int side=i==0?-1:1;
            var seam=Mirror(notch,side);
            hull.Face(nose,seam,tail,FlightMesh.Rgb(side>0?0xb0d8d8:0xd4b98d));
            hull.Face(nose,keel,seam,FlightMesh.Rgb(side>0?0x557f90:0x60808e));
            hull.Face(tail,seam,keel,FlightMesh.Rgb(0xb0d8d8));
        }
        hull.Upload();
        bodyMesh=hull.Mesh;
        body=FlightMesh.Place(parent,"Folded glider",bodyMesh,material);

        // Author one wing relative to its hinge. The second instance is its mirror.
        var wing=new FlightMesh("Folded paper wing");
        Vector3 front=nose-notch, end=tip-notch;
        Vector3 capFront=Vector3.Lerp(end,front,.29f), capBack=end*.69f;
        Vector3 pleat=end*.30f;
        wing.Face(Vector3.zero,front,pleat,FlightMesh.Rgb(0xb0bfd1));
        wing.Quad(pleat,front,capFront,capBack,FlightMesh.Rgb(0xe1e8e9));
        wing.Face(capFront,end,capBack,FlightMesh.Rgb(0xd49a6d));
        wing.Upload();
        wingMesh=wing.Mesh;
        for(int i=0;i<2;i++)
        {
            int side=i==0?-1:1;
            var w=FlightMesh.Place(body,side<0?"Left wing":"Right wing",wingMesh,material);
            w.localPosition=Mirror(notch,side);
            w.localRotation=Quaternion.AngleAxis(side*FoldAngle,Mirror(crease,side));
            w.localScale=new Vector3(side,1,1);
        }
    }
    private static Vector3 Mirror(Vector3 p,int side)=>new(side*p.x,p.y,p.z);

    internal void Draw(Vector3 position,Quaternion attitude)=>body.SetLocalPositionAndRotation(position,attitude);
    internal static Vector3 TrailSocket(int side)
    {
        var offset=Quaternion.AngleAxis(FoldAngle,crease)*((tip-notch)*.83f);
        return Mirror(notch+offset,side);
    }
    internal void Dispose()
    {
        Object.Destroy(wingMesh);
        Object.Destroy(bodyMesh);
    }
}
