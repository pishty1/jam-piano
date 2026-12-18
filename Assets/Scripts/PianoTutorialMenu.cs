using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// The visible row and its ray target share one rectangle in panel space.
internal sealed class PianoTutorialMenu
{
    private const int PageSize = 4;
    private readonly Transform root;
    private readonly TextMesh heading, jamHelp;
    private readonly Button[] buttons = new Button[PageSize+2];
    private readonly PianoOverlay overlay;
    private readonly PianoPractice music;
    private readonly string[] titles;
    private readonly Action<Renderer,Color> tint;
    private readonly Action<int,int> play;
    private enum Screen { Library, Pieces, Settings, Sound, Connection, Display, PieceModes, JamTracks, JamTools, JamTonic, JamScaleList, Flight, Completion }
    private readonly Action<PianoScale,int> explore;
    private static readonly (string Title,PianoScale Scale)[] jamTracks={
        ("A Dorian · funk",PianoScale.FunkJam),
        ("G7 · call and response",PianoScale.G7Jam),
        (PianoScale.AHarmonicMinor.Name,PianoScale.AHarmonicMinor),
        (PianoScale.CMelodicMinor.Name,PianoScale.CMelodicMinor),
        (PianoScale.GPhrygianDominant.Name,PianoScale.GPhrygianDominant),
        (PianoScale.FLydianDominant.Name,PianoScale.FLydianDominant)
    };
    private PianoScale browseScale;
    internal bool PickingTonic => Open && screen==Screen.JamTonic;
    private static readonly Screen[] categories = { Screen.Pieces, Screen.JamTools, Screen.Flight, Screen.Settings };
    private static readonly Screen[] settings = { Screen.Sound, Screen.Display, Screen.Connection };
    private static class PieceList
    {
        internal static readonly (int Id,int Notes)[] Rows = new[] {
            PianoPractice.TwoHandOde, PianoPractice.DvorakLargo, PianoPractice.PetzoldMinuet, PianoPractice.ChopinAPrelude,
            PianoPractice.BachCPrelude, PianoPractice.ChopinWaltzB150, PianoPractice.SatieGnossienne, PianoPractice.BachInvention,
            PianoPractice.ChopinWaltz, PianoPractice.RachmaninoffPrelude
        }.Select(id => (Id:id, Notes:PianoPractice.PieceNoteCount(id))).OrderBy(piece => piece.Notes).ToArray();
    }
    private Screen Parent => screen switch {
        Screen.PieceModes => Screen.Pieces,
        Screen.JamTracks => Screen.JamTools,
        Screen.JamTonic => Screen.JamTools,
        Screen.JamScaleList => Screen.JamTonic,
        Screen.Sound or Screen.Display or Screen.Connection => Screen.Settings,
        _ => Screen.Library
    };
    internal string BackDestination => screen == Screen.JamTools ? "Resume" : SectionTitle(Parent);
    private string completedTitle;
    private readonly Action replay,freePlay;
    internal bool AtCompletion => screen==Screen.Completion && Open;
    private Screen screen, lastSelectionScreen;
    private int modePiece=PianoPractice.ChopinWaltz, lastModePiece=PianoPractice.ChopinWaltz;
    private int lastSelectionPage;
    internal bool AtLibrary => screen == Screen.Library;
    private readonly Action changed;
    // Four choices, previous page, next page, back. Keep each number on the
    // same physical white key throughout all menu screens.
    private static readonly int[] numberKeys={60,62,64,65,67,71,74};
    internal static int NumberFor(int note)=>Array.IndexOf(numberKeys,note)+1;
    private int page, hover = -1;
    internal string Heading => heading.text;
    internal string SpokenRow(int i)
    {
        var button=buttons[i];
        return button.Face.gameObject.activeSelf ? button.Label.text+"   "+button.Keys.text : "";
    }
    internal bool MultiplePages => Count>PageSize;
    internal event Action PinKeyboardRequested;
    internal bool Connecting => screen == Screen.Connection && Open;
    internal void ShowConnection() { root.gameObject.SetActive(true); OpenSection(Screen.Connection); }
    internal bool Open => root.gameObject.activeSelf;

    private sealed class Button
    {
        internal Rect Bounds;
        internal Renderer Face;
        internal TextMesh Label, Keys;
    }

    internal PianoTutorialMenu(Transform panel, PianoOverlay overlay, PianoPractice music, Action<Renderer,Color> tint, Action<int,int> play,
        Action<PianoScale,int> explore, Action changed, Action replay, Action freePlay)
    {
        this.overlay = overlay;
        this.music = music;
        titles = music.ExerciseNames;
        this.tint = tint;
        this.play = play;
        this.explore = explore;
        this.changed = changed;
        this.replay=replay;this.freePlay=freePlay;
        root = new GameObject("Tutorial menu").transform;
        root.SetParent(panel,false);
        heading = QuestPianoApp.Label(root,"Player menu",.016f,Color.white);
        heading.transform.localPosition = new Vector3(-.245f,.06f,-.004f);
        jamHelp=QuestPianoApp.Label(root,"",.011f,Color.white,TextAnchor.UpperCenter);
        jamHelp.transform.localPosition=new Vector3(0,-.074f,-.004f);
        for (int i=0; i<PageSize; i++)
        {
            var b = buttons[i] = Make(new Rect(-.247f,.017f-i*.0285f,.494f,.0255f),.012f,TextAnchor.MiddleLeft);
            b.Keys = QuestPianoApp.Label(root," ",.011f,new Color(.65f,1f,.82f),TextAnchor.MiddleRight);
            b.Keys.transform.localPosition = new Vector3(b.Bounds.xMax-.009f,b.Bounds.center.y,-.004f);
        }
        buttons[PageSize] = Make(new Rect(.059f,.046f,.091f,.026f),.011f,TextAnchor.MiddleCenter);
        buttons[PageSize+1] = Make(new Rect(.156f,.046f,.091f,.026f),.011f,TextAnchor.MiddleCenter);
        root.gameObject.SetActive(false);
    }

    private Button Make(Rect bounds, float size, TextAnchor anchor)
    {
        var face = GameObject.CreatePrimitive(PrimitiveType.Quad);
        face.name = "Tutorial button";
        UnityEngine.Object.Destroy(face.GetComponent<Collider>());
        face.transform.SetParent(root,false);
        face.transform.localScale = new Vector3(bounds.width,bounds.height,1);
        face.transform.localPosition = new Vector3(bounds.center.x,bounds.center.y,-.002f);
        var label = QuestPianoApp.Label(root," ",size,Color.white,anchor);
        float x = anchor == TextAnchor.MiddleCenter ? bounds.center.x : bounds.xMin+.009f;
        label.transform.localPosition = new Vector3(x,bounds.center.y,-.004f);
        return new Button { Bounds=bounds, Face=face.GetComponent<Renderer>(), Label=label };
    }

    internal void Show(bool currentTutorial = false)
    {
        if (currentTutorial) modePiece=lastModePiece;
        screen = currentTutorial ? lastSelectionScreen : Screen.Library;
        page = currentTutorial ? lastSelectionPage : 0;
        root.gameObject.SetActive(true);
        if(currentTutorial && music.ExploredScale?.IsJam==true) { OpenJamBrowser(Screen.JamTools); return; }
        Refresh();
    }
    private void OpenJamBrowser(Screen section)
    {
        browseScale=music.ExploredScale?.IsJam==true ? music.ExploredScale : PianoScale.FunkJam;
        root.gameObject.SetActive(true);
        OpenSection(section);
    }
    internal void PickJamTonic() => OpenJamBrowser(Screen.JamTonic);

    internal void SelectTonic(int note)
    {
        if(!PickingTonic || note<0 || note>127)return;
        browseScale=browseScale.WithTonic(note);
        OpenSection(Screen.JamScaleList);
    }
    internal void ShowCompletion(string title)
    {
        screen=Screen.Completion;
        completedTitle=title;
        page=0;
        root.gameObject.SetActive(true);
        Refresh();
    }

    internal void Close()
    {
        if (!Open) return;
        completedTitle=null;
        root.gameObject.SetActive(false);
        overlay.SetMenuNumbers(0);
        changed();
    }
    internal void Back()
    {
        if(AtCompletion){Close();freePlay();}
        else if(screen==Screen.JamTools)Close();
        else if(!AtLibrary)
        {
            int parentPage = screen == Screen.PieceModes ? Array.FindIndex(PieceList.Rows,piece => piece.Id==modePiece)/PageSize : 0;
            OpenSection(Parent,parentPage);
        }
        else if(completedTitle!=null)ShowCompletion(completedTitle);
        else Close();
    }

    private void OpenSection(Screen section, int nextPage = 0)
    {
        screen = section;
        page = nextPage;
        Refresh();
    }

    private int DrillEntry => PianoSectionPractice.Supports(modePiece) ? 4 : TwoHandScores.OpeningBars(modePiece)>0 ? 2 : 1;

    private int Count => screen switch {
        Screen.Library => categories.Length,
        Screen.Connection => 3,
        Screen.Sound => 3,
        Screen.Pieces => PieceList.Rows.Length,
        Screen.PieceModes => DrillEntry+1,
        Screen.Settings => settings.Length+1,
        Screen.Completion => 2,
        Screen.JamTracks => jamTracks.Length,
        Screen.JamTools => 3,
        Screen.JamTonic => 1,
        Screen.JamScaleList => PianoScale.PickerCount,
        _ => 4
    };

    private string SectionTitle(Screen section) => section switch {
        Screen.Library => "Player menu",
        Screen.Pieces => "Learn Pieces",
        Screen.Settings => "Settings",
        Screen.Connection => "Piano connection",
        Screen.Sound => "Tempo & sound",
        Screen.Display => "Keyboard & VR",
        Screen.Completion => completedTitle+" complete",
        Screen.Flight => "Paper Flight",
        Screen.PieceModes => titles[modePiece],
        Screen.JamTracks => "Groove presets",
        Screen.JamTools => "Grooving",
        Screen.JamTonic => "Tap your home note",
        Screen.JamScaleList => browseScale.DegreeName(0)+" · Choose a scale",
        _ => throw new ArgumentOutOfRangeException(nameof(section))
    };

    internal static string ModeShortcut(bool controller) => controller
        ? "Right stick left = previous mode · right = next mode"
        : "Right hand: slide 9 cm left or right to change mode.";
    internal static string ScaleShortcut(bool controller) => controller
        ? "Right stick up = next home note · down = pick home and scale"
        : "Raise your open left hand, tap a home note, then a numbered scale.";
    internal void UpdateJamHelp(bool controller)
    {
        if(!jamHelp.gameObject.activeSelf)return;
        string help=screen==Screen.JamScaleList ? "Tap the matching number on the piano.  P = previous page   N = next page" :
            controller ? ControllerJamHelp : HandJamHelp;
        QuestPianoApp.Put(jamHelp,help,.48f);
    }
    private static readonly string ControllerJamHelp="While playing: "+ModeShortcut(true)+"\n"+ScaleShortcut(true);
    private static readonly string HandJamHelp="While playing: "+ModeShortcut(false)+"\n"+ScaleShortcut(false);

    private void Refresh()
    {
        hover = -1;
        jamHelp.gameObject.SetActive(screen==Screen.JamTracks || screen==Screen.JamTools || screen==Screen.JamScaleList);
        changed();
        string headingText = SectionTitle(screen);
        if (screen == Screen.JamTools) headingText += " · "+browseScale.Name;
        if (MultiplePages) headingText += $"   ·   {page+1}/{(Count+PageSize-1)/PageSize}";
        QuestPianoApp.Put(heading,headingText,Count>PageSize ? .29f : .485f);
        int numberOffset=screen==Screen.JamScaleList ? page*PageSize : 0;
        int enabledNumbers=1<<7;
        for (int i=0; i<buttons.Length; i++)
        {
            int entry = page*PageSize+i;
            bool active = i<PageSize ? entry<Count : i==PageSize ? page>0 : (page+1)*PageSize<Count;
            var b = buttons[i];
            b.Face.gameObject.SetActive(active);
            b.Label.gameObject.SetActive(active);
            if (b.Keys != null) b.Keys.gameObject.SetActive(active);
            if (!active) continue;
            enabledNumbers|=1<<(i+1);
            if (i < PageSize)
            {
                string name = screen switch {
                    Screen.Flight => entry==0 ? "Start flight" : entry==2 ? "Star cruise" : entry==3 ? "C major · start scales" : "Background sound · "+(music.FlightSoundEnabled ? "On" : "Off"),
                    Screen.Completion => i==0 ? "Replay tutorial" : "Choose another tutorial",
                    Screen.PieceModes when entry==DrillEntry => "Continuous · 2-bar drill",
                    Screen.PieceModes when TwoHandScores.OpeningBars(modePiece)>0 =>
                        entry==0 ? $"Opening {TwoHandScores.OpeningBars(modePiece)} bars" : "Complete piece",
                    Screen.PieceModes => entry switch {
                        0 => "Guided · note by note", 1 => "Practice levels · play along",
                        2 => $"Blind tests · {(music.BlindTests ? "On" : "Off")}", _ => "Scale to phrase"
                    },
                    Screen.JamTracks => jamTracks[entry].Title,
                    Screen.JamTools => entry switch {0=>"Choose home note & scale",1=>"Choose groove",_=>"Player menu"},
                    Screen.JamTonic => "Use "+browseScale.DegreeName(0)+" as home",
                    Screen.JamScaleList => PianoScale.PickerName(entry),
                    Screen.Library => categories[entry]==Screen.Flight ? "Play" : SectionTitle(categories[entry]),
                    Screen.Pieces => $"{titles[PieceList.Rows[entry].Id]}   ·   {PieceList.Rows[entry].Notes:N0} notes",
                    Screen.Connection => ((int)music.Connection == entry ? "✓  " : "") + (entry switch {
                        0 => "Keyboard in Quest · USB", 1 => "Keyboard on computer · Wi-Fi", _ => "Acoustic piano · microphone"
                    }),
                    Screen.Settings => entry==settings.Length ? "Pin keyboard corners" : SectionTitle(settings[entry]),
                    Screen.Sound => entry switch {
                        0 => $"Tutorial tempo · {music.StartingTempo}%",
                        1 => ToggleLabel("Metronome",music.Metronome),
                        _ => music.AcousticMode ? "Piano sound · acoustic instrument" :
                            music.WifiMode ? "Piano sound · computer headphones" : ToggleLabel("MIDI piano sound",music.MidiSoundEnabled)
                    },
                    Screen.Display => entry switch {
                        0 => ToggleLabel("Key names",overlay.ShowNames),
                        1 => ToggleLabel("Tutorial full VR",overlay.ImmersiveRequested),
                        2 => overlay.SelectedWorld==PianoOverlay.World.GrandFlock ? "VR world · Symphonic flock" : "VR world · Aurora",
                        _ => ToggleLabel("Main keyboard in VR",overlay.MainKeysVisible)
                    },
                    _ => throw new InvalidOperationException("Missing menu rows for "+screen)
                };
                QuestPianoApp.Put(b.Label,name,screen==Screen.Pieces ? .441f : .335f);
                QuestPianoApp.Put(b.Keys,PickingTonic ? "" : (numberOffset+i+1).ToString(),.13f);
            }
            else QuestPianoApp.Put(b.Label,i==PageSize ? "P  Prev" : "N  Next",b.Bounds.width-.01f);
            ColorButton(i);
        }
        overlay.SetMenuNumbers(PickingTonic ? 0 : enabledNumbers,numberOffset);
    }
    private static string ToggleLabel(string label,bool enabled) => label+" · "+(enabled ? "On" : "Off");
    private void ColorButton(int i) => tint(buttons[i].Face,i==hover ? new Color(.16f,.47f,.39f) : new Color(.075f,.22f,.23f));

    internal int Hit(Vector3 local)
    {
        for (int i=0; i<buttons.Length; i++)
            if (buttons[i].Face.gameObject.activeSelf && buttons[i].Bounds.Contains(new Vector2(local.x,local.y))) return i;
        return -1;
    }
    internal void Hover(int next)
    {
        if (next==hover) return;
        int prior=hover; hover=next;
        if (prior>=0) ColorButton(prior);
        if (next>=0) ColorButton(next);
    }
    internal void SelectNotes(ISet<int> keys)
    {
        if (!Open || keys.Count!=1)return;
        int note=-1;
        foreach(int pressed in keys)note=pressed;
        if(PickingTonic) { SelectTonic(note); return; }
        int number=NumberFor(note);
        if(number==7)Back();
        else if(number>0)Select(number-1);
    }

    internal void Select(int row)
    {
        if (!Open || row<0 || row>=buttons.Length || !buttons[row].Face.gameObject.activeSelf) return;
        if(AtCompletion)
        {
            if(row==0){Close();replay();}
            else if(row==1)Show();
            return;
        }
        if (row>=PageSize) { page += row==PageSize ? -1 : 1; Refresh(); return; }
        if (screen==Screen.PieceModes && PianoSectionPractice.Supports(modePiece) && row==2)
        {
            music.SetBlindTests(!music.BlindTests);
            PlayerPrefs.SetInt("Jam.BlindTests",music.BlindTests ? 1 : 0);
            PlayerPrefs.Save();
            Refresh();
            return;
        }
        int entry = page*PageSize+row;
        if (screen==Screen.Library)
        {
            var category=categories[entry];
            if(category==Screen.JamTools) explore(PianoScale.FunkJam,0);
            else OpenSection(category);
            return;
        }
        if (screen==Screen.Connection) { music.SetConnection((PianoPractice.PianoConnection)entry); Refresh(); return; }
        if (screen==Screen.Settings)
        {
            if (entry==settings.Length) PinKeyboardRequested?.Invoke();
            else OpenSection(settings[entry]);
            return;
        }
        if (screen==Screen.Flight)
        {
            if (entry==0 || entry==2 || entry==3)
            {
                lastSelectionScreen=screen; lastSelectionPage=page;
                play(PianoPractice.PaperFlight,entry==2 ? PianoFlight.CruiseChoice : entry==3 ? PianoFlight.ScaleChoice : -1);
            }
            else
            {
                music.SetFlightSound(!music.FlightSoundEnabled);
                PlayerPrefs.SetInt("Jam.FlightSound",music.FlightSoundEnabled ? 1 : 0);
                PlayerPrefs.Save(); Refresh();
            }
            return;
        }
        if(screen==Screen.JamTools)
        {
            if(entry==0)PickJamTonic();
            else if(entry==1)OpenSection(Screen.JamTracks);
            else Show();
            return;
        }
        if(PickingTonic) { SelectTonic(browseScale.RootNote(0)); return; }
        if(screen==Screen.JamScaleList)
        {
            var selected=browseScale.WithPickerMode(entry);
            Close();
            music.ChangeJam(selected);
            return;
        }
        if (screen == Screen.Display)
        {
            switch(entry)
            {
                case 0: overlay.ToggleNames(); break;
                case 1: overlay.ToggleImmersion(); break;
                case 2: overlay.ToggleWorld(); break;
                case 3: overlay.ToggleMainKeys(); break;
            }
            Refresh();
            return;
        }
        if (screen == Screen.Sound)
        {
            switch(entry)
            {
                case 0:
                    music.SetTempo(music.StartingTempo <= PianoPractice.MinimumTempo ? 100 : music.StartingTempo-25);
                    PlayerPrefs.SetInt("Jam.TutorialTempo",music.StartingTempo);
                    break;
                case 1:
                    music.SetMetronome(!music.Metronome);
                    PlayerPrefs.SetInt("Jam.Metronome",music.Metronome ? 1 : 0);
                    break;
                case 2:
                    if (music.Connection != PianoPractice.PianoConnection.Usb) break;
                    music.SetMidiSound(!music.MidiSoundEnabled);
                    PlayerPrefs.SetInt("Jam.MidiSound",music.MidiSoundEnabled ? 1 : 0);
                    break;
            }
            PlayerPrefs.Save();
            Refresh();
            return;
        }
        if (screen == Screen.Pieces)
        {
            modePiece=PieceList.Rows[entry].Id;
            OpenSection(Screen.PieceModes);
            return;
        }
        lastModePiece=modePiece;
        lastSelectionScreen = screen;
        lastSelectionPage = page;
        if (screen == Screen.PieceModes && entry==DrillEntry) play(modePiece,PianoSectionPractice.DrillChoice);
        else if (screen == Screen.PieceModes && TwoHandScores.OpeningBars(modePiece)>0)
            play(modePiece,row==0 ? TwoHandScores.OpeningChoice : -1);
        else if (screen == Screen.PieceModes) play(modePiece,row==3 ? PianoPhraseLab.Choice : row==0 ? -1 : PianoSectionPractice.MenuChoice);
        else if (screen == Screen.JamTracks) explore(jamTracks[entry].Scale,0);
    }
}
