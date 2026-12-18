using System;
using UnityEngine;

internal sealed class PianoPanelPlacement
{
    [Serializable] class Pin { public Vector3 position; public Quaternion rotation; }
    const string Preference="jam.piano.panelOffset.v1";
    Pin saved;
    Pose handOffset, world;
    float scale;
    bool worldPinned;
    internal bool Dragging {get; private set;}

    internal void Load()
    {
        string value=PlayerPrefs.GetString(Preference,"");
        if(string.IsNullOrEmpty(value))return;
        try { saved=JsonUtility.FromJson<Pin>(value); } catch(ArgumentException) { saved=null; }
        if(saved!=null && (!(saved.position.sqrMagnitude<100) ||
            !(Mathf.Abs(Quaternion.Dot(saved.rotation,saved.rotation)-1)<.01f)))saved=null;
    }

    internal static Pose Relative(Pose reference,Pose pose)
    {
        var inverse=Quaternion.Inverse(reference.rotation);
        return new Pose(inverse*(pose.position-reference.position),inverse*pose.rotation);
    }
    internal static Pose From(Pose reference,Pose offset) =>
        new Pose(reference.position+reference.rotation*offset.position, reference.rotation*offset.rotation);

    internal void Begin(Pose hand,Pose panel,float currentScale)
    {
        handOffset=Relative(hand,panel);
        world=panel;scale=currentScale;Dragging=true;
    }
    internal void Drag(Pose hand,float stick,float seconds)
    {
        if(!Dragging)return;
        if(Mathf.Abs(stick)>.16f)
            handOffset.position.z=Mathf.Clamp(handOffset.position.z+stick*.65f*seconds,.12f,3.6f);
        world=From(hand,handOffset);
    }
    internal void Release(Pose? board)
    {
        if(!Dragging)return;
        Dragging=false;worldPinned=true;
        if(board.HasValue)Save(board.Value);
    }
    void Save(Pose board)
    {
        var offset=Relative(board,world);
        saved=new Pin{position=offset.position,rotation=offset.rotation};
        PlayerPrefs.SetString(Preference,JsonUtility.ToJson(saved)); PlayerPrefs.Save();
        worldPinned=false;
    }
    internal bool Place(Transform panel,Pose? board)
    {
        if(!Dragging && worldPinned && board.HasValue) Save(board.Value);
        if(Dragging || worldPinned) { panel.localScale=Vector3.one*scale;panel.SetPositionAndRotation(world.position,world.rotation);return true; }
        if(saved==null || !board.HasValue)return false;
        Pose target=From(board.Value,new Pose(saved.position,saved.rotation));
        panel.localScale=Vector3.one*.84f;panel.SetPositionAndRotation(target.position,target.rotation);
        return true;
    }
    internal void Recenter() { Dragging=false;worldPinned=false; }
    internal void Dock()
    {
        Recenter();saved=null;PlayerPrefs.DeleteKey(Preference);PlayerPrefs.Save();
    }
}
