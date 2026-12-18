// Coordinates use fifths across a row and major thirds along the rising right diagonal.
internal sealed class PianoTonnetz
{
    internal const int Columns=7, Rows=4;
    internal static int Pitch(int col,int row) => (2+7*(col-row/2)+4*row+12)%12;
    internal int Tonic { get; private set; }
    internal bool Minor { get; private set; }
    internal PianoScale Scale { get; private set; } = PianoScale.CMajor;
    internal int ChordRoot { get; private set; } = -1;
    internal bool MinorChord { get; private set; }
    internal int ChordMask { get; private set; }
    internal string ChordCaption { get; private set; } = "Choose a triangle";
    internal int Revision { get; private set; }
    internal enum Step { Major, Minor, Explore }
    internal Step CurrentStep { get; private set; }
    internal bool Guided => CurrentStep!=Step.Explore;
    internal int KeepMask { get; private set; }
    internal int LiftMask { get; private set; }
    internal int PlayMask { get; private set; } = MajorMask;
    private const int MajorMask=(1<<0)|(1<<4)|(1<<7), MinorMask=(1<<0)|(1<<3)|(1<<7);
    private string neighbor;
    internal string Hint => CurrentStep switch {
        Step.Major => "Play C, E and G together, or select the outlined triangle.",
        Step.Minor => "Hold C and G. Lift E and press Eb, or select the adjoining triangle.",
        _ => neighbor ?? "Select a triangle for a chord. Select a note to change home."
    };

    internal void Explore()
    {
        CurrentStep=Step.Explore;
        KeepMask=LiftMask=0;
        PlayMask=ChordMask;
        neighbor=null;
        Revision++;
    }

    internal PianoPractice.KeyAction Cue(int note)
    {
        int bit=1<<(note%12);
        if ((KeepMask&bit)!=0) return PianoPractice.KeyAction.Hold;
        if ((LiftMask&bit)!=0) return PianoPractice.KeyAction.Lift;
        return (PlayMask&bit)!=0 ? PianoPractice.KeyAction.Press : PianoPractice.KeyAction.None;
    }

    internal string DescribeNode(int pitch)
    {
        string home=NoteLabel(Tonic);
        if(pitch==Tonic) return $"{home} is home. Every {home} has a diamond.";
        int degree=Scale.DegreeOf(pitch);
        string relation=degree>=0 ? $"degree {degree+1}" : "outside the scale";
        return $"{NoteLabel(pitch)} is {relation} in {Scale.Name}. Select it to move home.";
    }

    internal void ChooseTonic(int note)
    {
        if(Guided) Explore();
        SetScale(note%12,Minor);
    }
    internal void ChooseMode(bool minor)
    {
        if(Guided) Explore();
        SetScale(Tonic,minor);
    }
    private void SetScale(int pitch,bool minor)
    {
        Tonic=pitch; Minor=minor; neighbor=null;
        Scale=PianoScale.ChartScale(pitch,minor);
        Revision++;
    }
    internal void ChooseChord(int pitch,bool minor)
    {
        if(Guided && (pitch!=0 || minor!=(CurrentStep==Step.Minor))) return;
        if(ChordRoot==pitch && MinorChord==minor) return;
        int previous=ChordMask;
        ChordRoot=pitch; MinorChord=minor;
        ChordMask=(1<<pitch)|(1<<((pitch+(minor?3:4))%12))|(1<<((pitch+7)%12));
        var chord=PianoScale.ChartScale(pitch,minor);
        ChordCaption=chord.Name+"   ·   "+chord.ChordNotes(0);
        int from=previous & ~ChordMask, to=ChordMask & ~previous;
        KeepMask=LiftMask=0; PlayMask=ChordMask;
        neighbor=null;
        if(previous!=0 && from!=0 && (from&(from-1))==0 && to!=0 && (to&(to-1))==0)
        {
            KeepMask=previous & ChordMask; LiftMask=from; PlayMask=to;
            string shared="",before="",after="";
            for(int p=0;p<12;p++)
            {
                int bit=1<<p;
                if((previous & ChordMask & bit)!=0) shared+= (shared.Length==0?"":" and ")+NoteLabel(p);
                if(from==bit) before=NoteLabel(p);
                if(to==bit) after=NoteLabel(p);
            }
            neighbor=$"Keep {shared}. Move {before} to {after}.";
        }
        if(CurrentStep==Step.Major)
        {
            CurrentStep=Step.Minor;
            KeepMask=MajorMask & MinorMask; LiftMask=MajorMask & ~MinorMask; PlayMask=MinorMask & ~MajorMask;
        }
        else if(CurrentStep==Step.Minor)
        {
            CurrentStep=Step.Explore;
            neighbor="C and G stayed. E moved to Eb. Select any triangle to explore.";
        }
        Revision++;
    }
    internal string NoteLabel(int pitch)
    {
        int degree=Scale.DegreeOf(pitch);
        return degree>=0 ? Scale.DegreeName(degree) : chromatic[pitch];
    }
    private static readonly string[] chromatic={"C","Db","D","Eb","E","F","F#","G","Ab","A","Bb","B"};
}
