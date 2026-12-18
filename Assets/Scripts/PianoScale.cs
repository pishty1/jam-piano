using System;
using System.Linq;

// The guided major-scale exercise uses seven degrees. Jam overlays use the selected scale's size.
internal sealed class PianoScale
{
    internal const int Degrees = 7;
    private static readonly int[] majorIntervals = { 0, 2, 4, 5, 7, 9, 11 };
    private static readonly string[] numerals = { "I", "ii", "iii", "IV", "V", "vi", "vii°" };
    private static readonly string[] qualities = { "major", "minor", "minor", "major", "major", "minor", "diminished" };
    internal static readonly PianoScale AMajor = new PianoScale(57, new[] { "A", "B", "C#", "D", "E", "F#", "G#" });

    internal readonly string Name, Notes, Character, JamCaption;
    private readonly int tonic;
    private readonly int[] intervals;
    // A, D, G, C, F, Bb, Eb, Ab, Db, F#, B, E.
    static readonly int[] jamRoots = {57,50,55,48,53,58,51,56,49,54,59,52};
    static readonly string rootLetters="ADGCFBEADFBE";
    static readonly char[] letters = {'A','B','C','D','E','F','G'};
    static readonly int[] naturals = {9,11,0,2,4,5,7};
    static readonly string[] modes = {"Ionian","Dorian","Phrygian","Lydian","Mixolydian","Aeolian","Locrian",
        "harmonic minor","melodic minor","Phrygian dominant","Lydian dominant",
        "major pentatonic","minor pentatonic","major blues","minor blues"};
    internal static readonly string[] FamilyNames={"Major modes","Pentatonic & blues","Melodic minor","Harmonic minor"};
    private static readonly int[][] familyModes={new[]{0,1,2,3,4,5,6},new[]{11,12,13,14},new[]{8,10},new[]{7,9}};
    private static readonly int[] browseOrder=familyModes.SelectMany(family=>family).ToArray();
    // Offer the familiar major and natural minor choices first, then every remaining mode.
    private static readonly int[] pickerModes=new[]{0,5}.Concat(browseOrder.Where(mode=>mode!=0 && mode!=5)).ToArray();
    internal static int PickerCount => pickerModes.Length;
    internal static string PickerName(int entry) => pickerModes[entry] switch {
        0 => "Major (Ionian)", 5 => "Natural minor (Aeolian)", int mode => modes[mode]
    };
    internal PianoScale WithPickerMode(int entry) => Jam(rootIndex,pickerModes[entry],groove);
    internal static int FamilySize(int family) => familyModes[family].Length;
    internal static string ModeName(int family,int entry) => modes[familyModes[family][entry]];
    static readonly int[][] extraPatterns={
        new[]{0,2,3,5,7,8,11},new[]{0,2,3,5,7,9,11},
        new[]{0,1,4,5,7,8,10},new[]{0,2,4,6,7,9,10},
        new[]{0,2,4,7,9},new[]{0,3,5,7,10},new[]{0,2,3,4,7,9},new[]{0,3,5,6,7,10}
    };
    // Pentatonics skip letter names. The blue note uses the flattened third or fifth.
    private static readonly int[][] bluesLetters={new[]{0,1,2,4,5},new[]{0,2,3,4,6},
        new[]{0,1,2,2,4,5},new[]{0,2,3,4,4,6}};
    private static readonly int[] naturalMinor={0,2,3,5,7,8,10};
    internal static readonly PianoScale CMajor=new PianoScale(60,new[]{"C","D","E","F","G","A","B"});
    internal static readonly PianoScale AMinor=ChartScale(9,true);
    internal static readonly PianoScale GMajor=ChartScale(7,false);
    internal static readonly PianoScale BMinor=new PianoScale(59,new[]{"B","C#","D","E","F#","G","A"},naturalMinor);
    internal static readonly PianoScale CsMinor=new PianoScale(61,new[]{"C#","D#","E","F#","G#","A","B"},naturalMinor);
    internal static readonly PianoScale FMinor=new PianoScale(53,new[]{"F","G","Ab","Bb","C","Db","Eb"},naturalMinor);
    internal static readonly PianoScale AHarmonicMinor=Jam(0,7);
    internal static readonly PianoScale CMelodicMinor=Jam(3,8);
    internal static readonly PianoScale GPhrygianDominant=Jam(2,9);
    internal static readonly PianoScale FLydianDominant=Jam(4,10);
    internal static readonly PianoScale FunkJam = Jam(0,1);
    internal static readonly PianoScale PedalJam = Jam(1,5,Groove.Pedal);
    internal static readonly PianoScale NeoSoulJam = Jam(2,5,Groove.NeoSoul);
    enum Groove { Funk, Pedal, OneChord, NeoSoul }
    internal bool IsNeoSoulTrack => groove==Groove.NeoSoul && rootIndex==2 && modeIndex==5;

    // Low bass notes select the harmony while the backing video plays externally.
    internal int NeoSoulChord(int pitchClass) => pitchClass switch
    {
        3 => 5, 2 => 4, 7 => 0, 6 => 6, 10 => 2, _ => -1
    };
    private static readonly int[] neoSoulTones = {
        ChordBits(7,10,2,5,9), 0, ChordBits(10,2,5,8,0,7), 0,
        ChordBits(2,6,9,0,5), ChordBits(3,7,10,2), ChordBits(6,9,0,3)
    };
    private static int ChordBits(params int[] pitches)
    {
        int bits=0;
        foreach(int pitch in pitches) bits|=1<<pitch;
        return bits;
    }
    internal static readonly PianoScale G7Jam = Jam(2,4,Groove.OneChord);
    readonly Groove groove;
    internal bool IsOneChordJam => IsJam && groove==Groove.OneChord;
    internal bool HasPedalGroove => groove==Groove.Pedal && rootIndex==1 && modeIndex==5;
    readonly int rootIndex, modeIndex;
    readonly string[] noteNames;
    internal int NoteCount => intervals.Length;
    internal int PitchMask {get;}
    internal bool HasScaleChords => NoteCount==Degrees;
    internal PianoScale NextJam(bool changeRoot,int direction)
    {
        if(changeRoot)return Jam((rootIndex+direction+jamRoots.Length)%jamRoots.Length,modeIndex,groove);
        int next=(Array.IndexOf(browseOrder,modeIndex)+direction+browseOrder.Length)%browseOrder.Length;
        return Jam(rootIndex,browseOrder[next],groove);
    }
    internal PianoScale WithMode(int family,int entry) => Jam(rootIndex,familyModes[family][entry],groove);
    internal PianoScale WithTonic(int midi) => Jam(Array.FindIndex(jamRoots,n=>n%12==midi%12),modeIndex,groove);

    internal static PianoScale ChartScale(int pitch,bool minor)
    {
        int root=Array.FindIndex(jamRoots,n=>n%12==pitch);
        return BuildScale(root,minor?5:0,Groove.Funk,false);
    }

    static PianoScale Jam(int root,int mode,Groove groove=Groove.Funk) => BuildScale(root,mode,groove,true);

    static PianoScale BuildScale(int root,int mode,Groove groove,bool jam)
    {
        int tonic=jamRoots[root], letter=Array.IndexOf(letters,rootLetters[root]);
        var steps=mode>=Degrees ? extraPatterns[mode-Degrees] : new int[Degrees];
        var names=new string[steps.Length];
        for(int i=0;i<steps.Length;i++)
        {
            if(mode<Degrees) steps[i]=(majorIntervals[(mode+i)%Degrees]-majorIntervals[mode]+12)%12;
            int index=(letter+(steps.Length==Degrees ? i : bluesLetters[mode-11][i]))%Degrees;
            int accidental=(tonic+steps[i]-naturals[index]+18)%12-6;
            if(Math.Abs(accidental)>1 && ((mode==13 && i==2) || (mode==14 && i==3)))
            {
                index=(index+Degrees-1)%Degrees;
                accidental=(tonic+steps[i]-naturals[index]+18)%12-6;
            }
            names[i]=letters[index]+new string(accidental<0?'b':'#',Math.Abs(accidental));
        }
        return new PianoScale(tonic,names,steps,jam?root:-1,mode,groove);
    }
    private readonly int[] degreesByPitch = new int[12];
    private readonly string[] chordNames = new string[Degrees], chordNotes = new string[Degrees];

    private PianoScale(int tonic, string[] names, int[] jamIntervals = null,int root=-1,int mode=0,Groove groove=Groove.Funk)
    {
        this.tonic = tonic;
        this.groove=groove;
        rootIndex=root; modeIndex=mode; noteNames=names;
        intervals = jamIntervals ?? majorIntervals;
        Name = root<0 ? names[0]+(intervals[2]==3?" minor":" major") : names[0]+" "+modes[mode];
        Character = mode==11 || mode==13 ? "Major" : mode==12 || mode==14 ? "Minor" :
            intervals[4]==6 ? "Diminished" : intervals[2]==4 ? "Major" : "Minor";
        JamCaption = Name.IndexOf(Character,StringComparison.OrdinalIgnoreCase)>=0
            ? Name : Name+"  ·  "+Character;
        Notes = string.Join("  ", names);
        Array.Fill(degreesByPitch, -1);
        for (int d = 0; d < NoteCount; d++)
        {
            PitchMask |= 1 << (RootNote(d)%12);
            degreesByPitch[RootNote(d) % 12] = d;
            if(!HasScaleChords)continue;
            chordNames[d] = numerals[d] + "  " + names[d] + " " + qualities[d];
            chordNotes[d] = names[d] + "  " + names[(d+2)%Degrees] + "  " + names[(d+4)%Degrees];
        }
    }

    internal bool IsJam => rootIndex>=0;

    internal string JamChord(int d)
    {
        if(!HasScaleChords)return Notes;
        if(IsNeoSoulTrack)
            return d switch {5=>"Ebmaj7",4=>"D7#9",6=>"F#dim7",2=>"Bb13",_=>"Gm9"};
        if(HasPedalGroove && d==3)return "Gm9/D   D  G  Bb  F  A";
        int Distance(int n)=>(intervals[(d+n)%Degrees]-intervals[d]+12)%12;
        string quality=(Distance(2),Distance(4),Distance(6)) switch {
            (3,6,9)=>"dim7",(3,6,10)=>"m7b5",(4,8,11)=>"maj7#5",
            (3,7,11)=>"m(maj7)",(3,7,10)=>"m7",(4,7,11)=>"maj7",_=>"7"
        };
        return noteNames[d]+quality+"   "+chordNotes[d]+"  "+noteNames[(d+6)%Degrees];
    }
    internal int JamBassPitch(int degree) => IsNeoSoulTrack && degree==6 ? 6 : RootNote(degree)%12;
    internal int RootNote(int degree) => tonic + intervals[degree];
    internal int DegreeOf(int midi) => midi >= 0 && midi < 128 ? degreesByPitch[midi%12] : -1;
    internal string ChordName(int degree) => chordNames[degree];
    internal string ChordNotes(int degree) => chordNotes[degree];
    internal string DegreeName(int degree) => noteNames[degree];

    internal int ExerciseNote(int step)
    {
        int up = step <= Degrees ? step : 2 * Degrees - step;
        return up == Degrees ? tonic + 12 : RootNote(up);
    }

    internal enum Light { None, Member, Root }
    internal Light KeyLight(int midi, int chord)
    {
        int degree = DegreeOf(midi);
        if (IsNeoSoulTrack && chord>=0 && chord<Degrees && midi>=0 && midi<128 &&
            (neoSoulTones[chord] & (1<<(midi%12)))!=0) return Light.Root;
        if (degree < 0) return Light.None;
        if(!HasScaleChords)return degree==0 ? Light.Root : Light.Member;
        if (IsNeoSoulTrack && chord>=0) return Light.Member;
        if (IsJam && chord >= 0)
        {
            if(HasPedalGroove && chord==3 && degree==4)return Light.Root; // A, the ninth of Gm.
            int interval = (degree - chord + Degrees) % Degrees;
            return interval == 0 || interval == 2 || interval == 4 || interval == 6 ? Light.Root : Light.Member;
        }
        if (degree == (chord < 0 ? 0 : chord)) return Light.Root;
        if (chord < 0 || degree == (chord+2)%Degrees || degree == (chord+4)%Degrees) return Light.Member;
        return Light.None;
    }
}
