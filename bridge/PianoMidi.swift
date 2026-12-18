import AVFoundation
import CoreMIDI
import Foundation
import Network

// The listener and MIDI state are both owned by the main dispatch queue.
// CoreMIDI's high-priority callback copies only the note/controller fields.
private struct Key: Hashable {
    let source: MIDIEndpointRef
    let group: UInt8
    let channel: UInt8
    let note: UInt8
}

private func fail(_ message: String) -> Never {
    FileHandle.standardError.write(Data((message + "\n").utf8))
    exit(1)
}

private func check(_ status: OSStatus, _ operation: String) {
    if status != noErr { fail("\(operation) failed (OSStatus \(status))") }
}

private final class Metronome {
    let engine = AVAudioEngine()
    let player = AVAudioPlayerNode()
    let sampler = AVAudioUnitSampler()
    var voices = [UInt8:Int]()
    var loadedPiano = false
    let regular: AVAudioPCMBuffer
    let accented: AVAudioPCMBuffer
    var loggedPlayback = false

    init() {
        let format = AVAudioFormat(standardFormatWithSampleRate: 48000, channels: 1)!
        regular = Self.click(format, frequency: 1050, gain: 0.45)
        accented = Self.click(format, frequency: 1550, gain: 0.55)
        engine.attach(sampler)
        engine.connect(sampler, to: engine.mainMixerNode, format: nil)
        engine.attach(player)
        engine.connect(player, to: engine.mainMixerNode, format: format)
    }

    private static func click(_ format: AVAudioFormat, frequency: Double, gain: Double) -> AVAudioPCMBuffer {
        let frames = AVAudioFrameCount(format.sampleRate * 0.055)
        let buffer = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: frames)!
        buffer.frameLength = frames
        let samples = buffer.floatChannelData![0]
        for i in 0..<Int(frames) {
            let t = Double(i) / format.sampleRate
            let envelope = min(1, t / 0.001) * exp(-115 * t)
            samples[i] = Float(gain * envelope * sin(2 * .pi * frequency * t))
        }
        return buffer
    }

    func phraseNote(_ pitch: UInt8, _ velocity: UInt8) {
        do {
            if !loadedPiano {
                let bank = URL(fileURLWithPath: "/System/Library/Components/CoreAudio.component/Contents/Resources/gs_instruments.dls")
                try sampler.loadSoundBankInstrument(at: bank, program: 0, bankMSB: 121, bankLSB: 0)
                loadedPiano = true
            }
            if !engine.isRunning { try engine.start() }
            let generation = (voices[pitch] ?? 0) + 1
            voices[pitch] = generation
            sampler.startNote(pitch, withVelocity: velocity, onChannel: 0)
            DispatchQueue.main.asyncAfter(deadline: .now() + .milliseconds(400)) {
                if self.voices[pitch] == generation { self.sampler.stopNote(pitch, onChannel: 0) }
            }
        } catch {
            FileHandle.standardError.write(Data("Phrase audio failed: \(error)\n".utf8))
        }
    }

    func play(accent: Bool) {
        do {
            if !engine.isRunning { try engine.start() }
            let buffer = accent ? accented : regular
            if loggedPlayback {
                player.scheduleBuffer(buffer, at: nil, options: .interrupts)
            } else {
                player.scheduleBuffer(buffer, at: nil, options: .interrupts, completionCallbackType: .dataPlayedBack) { _ in
                    FileHandle.standardError.write(Data("Jam metronome played on Mac audio output\n".utf8))
                }
                loggedPlayback = true
            }
            if !player.isPlaying { player.play() }
        } catch {
            FileHandle.standardError.write(Data("Mac metronome output failed: \(error)\n".utf8))
        }
    }
}

private weak var currentKeyboard: MacKeyboard?
final class MacKeyboard {
    private var sources: Set<MIDIEndpointRef> = []
    private var held: Set<Key> = []
    private var pedals: Set<Key> = []
    private var client: MIDIClientRef = 0
    private var input: MIDIPortRef = 0
    let send: (UInt8, UInt8, UInt8) -> Void
    let sustain: (Bool) -> Void
    var sourceCount: UInt8 { UInt8(clamping: min(127, sources.count)) }

    init(send: @escaping (UInt8, UInt8, UInt8) -> Void, sustain: @escaping (Bool) -> Void = { _ in }) {
        self.send = send
        self.sustain = sustain
        check(MIDIClientCreateWithBlock("Quest Piano" as CFString, &client) { [weak self] notification in
            switch notification.pointee.messageID {
            case .msgObjectAdded, .msgObjectRemoved, .msgSetupChanged:
                DispatchQueue.main.async { self?.refreshSources() }
            default: break
            }
        }, "Creating MIDI client")

        check(MIDIInputPortCreateWithProtocol(client, "Piano input" as CFString, ._1_0, &input) { list, source in
            MIDIEventListForEachEvent(list, { source, _, message in
                guard message.type.rawValue == 2 else { return }
                let cv = message.channelVoice1
                let status = cv.status.rawValue
                guard status == 8 || status == 9 || status == 11 else { return }
                let endpoint = MIDIEndpointRef(UInt(bitPattern: source))
                let key = Key(source: endpoint, group: message.group, channel: cv.channel,
                              note: status == 11 ? cv.controlChange.index : cv.note.number)
                let value = status == 11 ? cv.controlChange.data : cv.note.velocity
                DispatchQueue.main.async { currentKeyboard?.handle(key, status: status, value: value) }
            }, source)
        }, "Opening MIDI input")
        refreshSources()
        currentKeyboard = self
    }

    func refreshSources() {
        let available = Set((0..<MIDIGetNumberOfSources()).map { MIDIGetSource($0) }.filter { $0 != 0 })
        let before = sources
        for source in sources.subtracting(available) {
            MIDIPortDisconnectSource(input, source)
            sources.remove(source)
            release(held.filter { $0.source == source })
            pedals = pedals.filter { $0.source != source }
            sustain(!pedals.isEmpty)
        }
        for source in available.subtracting(sources) {
            let ref = UnsafeMutableRawPointer(bitPattern: UInt(source))
            if MIDIPortConnectSource(input, source, ref) == noErr { sources.insert(source) }
        }
        if before != sources { send(0xfe, UInt8(clamping: min(127,sources.count)), 0) }
    }

    fileprivate func handle(_ key: Key, status: UInt32, value: UInt8) {
        guard sources.contains(key.source) else { return }
        if status == 11 {
            if key.note == 64 {
                if value >= 64 { pedals.insert(key) } else { pedals.remove(key) }
                sustain(!pedals.isEmpty)
            }
            if key.note == 120 || key.note == 121 || key.note == 123 {
                pedals = pedals.filter { !($0.source == key.source && $0.group == key.group && $0.channel == key.channel) }
                sustain(!pedals.isEmpty)
            }
            if key.note == 120 || key.note == 123 {
                release(held.filter { $0.source == key.source && $0.group == key.group && $0.channel == key.channel })
            }
        } else if status == 9 && value > 0 {
            held.insert(key)
            send(0x90, key.note, value)
        } else {
            release([key])
        }
    }

    private func release(_ keys: Set<Key>) {
        let notes = Set(held.intersection(keys).map { $0.note })
        held.subtract(keys)
        for note in notes where !held.contains(where: { $0.note == note }) { send(0x80, note, 0) }
    }

}

#if JAM_MAC_COMPANION
runMacPiano()
#else
private final class Bridge {
    lazy var metronome = Metronome()
    lazy var keyboard = MacKeyboard(send: { [weak self] in self?.send($0,$1,$2) })
    var peer: NWConnection?
    let listener: NWListener

    init(port: NWEndpoint.Port) throws {
        let params = NWParameters.tcp
        params.requiredLocalEndpoint = .hostPort(host: "127.0.0.1", port: port)
        params.allowLocalEndpointReuse = true
        listener = try NWListener(using: params)
        listener.newConnectionHandler = { [weak self] connection in self?.accept(connection) }
        listener.stateUpdateHandler = { state in
            switch state {
            case .ready: print("Listening on 127.0.0.1:\(port)")
            case .failed(let error): fail("Could not start MIDI bridge: \(error)")
            default: break
            }
        }

        _ = keyboard
        listener.start(queue: .main)
    }

    func accept(_ connection: NWConnection) {
        peer?.cancel()
        pitchPacket.removeAll()
        peer = connection
        connection.stateUpdateHandler = { [weak self, weak connection] state in
            guard let self, let connection, self.peer === connection else { return }
            switch state {
            case .ready:
                print("Quest MIDI reader connected (\(self.keyboard.sourceCount) MIDI inputs)")
                self.sendStatus()
                self.receiveBeats(connection)
            case .cancelled, .failed:
                self.peer = nil
            default: break
            }
        }
        connection.start(queue: .main)
    }

    var pitchPacket = [UInt8]()
    func receiveBeats(_ connection: NWConnection) {
        connection.receive(minimumIncompleteLength: 1, maximumLength: 64) { [weak self] bytes, _, done, error in
            guard let self, self.peer === connection else { return }
            if let bytes {
                for code in bytes {
                    if code == 0xF8 || code == 0xFA {
                        self.metronome.play(accent: code == 0xFA)
                    } else if code == 0x90 {
                        self.pitchPacket = [code]
                    } else if code < 128 && !self.pitchPacket.isEmpty {
                        self.pitchPacket.append(code)
                        if self.pitchPacket.count == 3 {
                            self.metronome.phraseNote(self.pitchPacket[1], self.pitchPacket[2])
                            self.pitchPacket.removeAll()
                        }
                    }
                }
            }
            if done || error != nil { connection.cancel() }
            else { self.receiveBeats(connection) }
        }
    }

    func sendStatus() { send(0xFE, keyboard.sourceCount, 0) }
    func send(_ type: UInt8, _ value: UInt8, _ velocity: UInt8) {
        guard let connection = peer else { return }
        connection.send(content: Data([type, value, velocity]), completion: .contentProcessed { error in
            if error != nil { connection.cancel() }
        })
    }
}

private let args = CommandLine.arguments
guard args.count <= 2, let port = UInt16(args.count == 2 ? args[1] : "39473"), port > 0 else {
    fail("Usage: swift PianoMidi.swift [TCP port 1…65535]")
}
private let bridge: Bridge
do { bridge = try Bridge(port: NWEndpoint.Port(rawValue: port)!) }
catch { fail("Could not create MIDI bridge: \(error)") }
RunLoop.main.run()
#endif
