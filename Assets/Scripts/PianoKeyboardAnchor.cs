using System;
using UnityEngine;

// Each scan establishes its own tracking frame. Visual refinements use coordinates
// relative to this anchor so headset movement also carries the fitted geometry.
public sealed class PianoKeyboardAnchor : IDisposable
{
    private GameObject origin;
    private OVRSpatialAnchor anchor;
    public Transform Frame => origin.transform;
    public int Whites { get; private set; }
    public Vector3[] Seed { get; private set; }
    public Vector3[] Display { get; private set; }
    public bool HasSpatialAnchor => anchor && anchor.Created;
    public string RoomId=>HasSpatialAnchor?anchor.Uuid.ToString():null;
    public bool Tracked => HasSpatialAnchor && anchor.IsTracked;

    public void Create(Vector3[] corners, int whites)
    {
        origin = new GameObject("Keyboard spatial anchor");
        origin.transform.position = (corners[0] + corners[2]) * .5f;
        Whites = whites;
        Seed = new Vector3[4];
        for (int i = 0; i < Seed.Length; i++) Seed[i] = Frame.InverseTransformPoint(corners[i]);
        Display = (Vector3[])Seed.Clone();
        anchor = origin.AddComponent<OVRSpatialAnchor>();
    }

    public void SetDisplay(Vector3[] corners) => Display = (Vector3[])corners.Clone();

    public async System.Threading.Tasks.Task<Guid> Persist()
    {
        if (!anchor || !await anchor.WhenCreatedAsync()) return Guid.Empty;
        var id=anchor.Uuid;
        return (await anchor.SaveAnchorAsync()).Success ? id : Guid.Empty;
    }

    public async System.Threading.Tasks.Task<bool> Restore(Guid id,Vector3[] local,int whites)
    {
        var matches=new System.Collections.Generic.List<OVRSpatialAnchor.UnboundAnchor>();
        var loaded=await OVRSpatialAnchor.LoadUnboundAnchorsAsync(new[]{id},matches);
        if(!loaded.Success || matches.Count!=1)return false;
        var found=matches[0];
        if(!found.Localized && !await found.LocalizeAsync(10))return false;
        if(!found.TryGetPose(out var pose))return false;
        origin=new GameObject("Saved keyboard spatial anchor");
        origin.transform.SetPositionAndRotation(pose.position,pose.rotation);
        anchor=origin.AddComponent<OVRSpatialAnchor>();
        found.BindTo(anchor);
        Seed=(Vector3[])local.Clone();
        SetDisplay(local);
        Whites=whites;
        return true;
    }

    public void Dispose() { if (origin) UnityEngine.Object.Destroy(origin); }
}
