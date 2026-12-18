import AppKit
import AVFoundation
import Network

// The sampler plays the actual keys on this Mac. Only lesson audio crosses Wi-Fi.
private final class HeadphoneMix {
    let engine = AVAudioEngine()
    let piano = AVAudioUnitSampler()
    let lesson = AVAudioPlayerNode()
    let format: AVAudioFormat
    private var scheduled = 0
    private var active = true

    init(rate: Double) throws {
        format = AVAudioFormat(standardFormatWithSampleRate: rate, channels: 2)!
        engine.attach(piano)
        engine.attach(lesson)
        engine.connect(piano, to: engine.mainMixerNode, format: nil)
        engine.connect(lesson, to: engine.mainMixerNode, format: format)
        let bank = URL(fileURLWithPath: "/System/Library/Components/CoreAudio.component/Contents/Resources/gs_instruments.dls")
        try piano.loadSoundBankInstrument(at: bank, program: 0, bankMSB: 121, bankLSB: 0)
        piano.volume = 0.8
        try engine.start()
    }

    func schedule(_ bytes: Data) {
        guard active, scheduled < 8, bytes.count == 2048 else { return }
        let frames = bytes.count / 4
        let buffer = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: UInt32(frames))!
        buffer.frameLength = UInt32(frames)
        let channels = buffer.floatChannelData!
        bytes.withUnsafeBytes { (raw: UnsafeRawBufferPointer) in
            for i in 0..<frames {
                for ch in 0..<2 {
                    let at = 4*i + 2*ch
                    let sample = UInt16(raw[at]) | UInt16(raw[at+1]) << 8
                    channels[ch][i] = Float(Int16(bitPattern: sample)) / 32768
                }
            }
        }
        scheduled += 1
        lesson.scheduleBuffer(buffer, completionCallbackType: .dataConsumed) { [weak self] _ in
            DispatchQueue.main.async { self?.scheduled -= 1 }
        }
        if !lesson.isPlaying && scheduled >= 2 { lesson.play() }
    }
    func stop() {
        active = false
        piano.sendController(64, withValue: 0, onChannel: 0)
        piano.sendController(120, withValue: 0, onChannel: 0)
        lesson.stop()
        engine.stop()
    }
}

private final class HeadphoneConnection {
    let report: (String) -> Void
    var connection: NWConnection?
    var keyboard: MacKeyboard!
    var mix: HeadphoneMix?
    private var timer: DispatchSourceTimer?
    private var configChange: NSObjectProtocol?
    private var retry: DispatchWorkItem?
    private var address = "", code = ""
    private var pending = Data()

    init(report: @escaping (String) -> Void) {
        self.report = report
        keyboard = MacKeyboard(send: { [weak self] status,note,velocity in
            guard let self, let mix = self.mix else { return }
            switch status {
            case 0x90: mix.piano.startNote(note, withVelocity: velocity, onChannel: 0)
            case 0x80: mix.piano.stopNote(note, onChannel: 0)
            case 0xfe: self.showInput(note)
            default: break
            }
            self.send(Data([status,note,velocity]))
        }, sustain: { [weak self] down in self?.mix?.piano.sendController(64, withValue: down ? 127 : 0, onChannel: 0) })
    }

    private func showInput(_ count: UInt8) {
        report(count > 0 ? "Connected · keyboard and lesson audio on this Mac" : "Connected · plug a MIDI keyboard into this Mac")
    }
    func start(address: String, code: String) {
        stop()
        self.address = address
        self.code = code
        dial()
    }
    func stop() {
        address = ""
        retry?.cancel()
        retry = nil
        clear()
    }
    private func clear() {
        if let observer = configChange { NotificationCenter.default.removeObserver(observer); configChange = nil }
        timer?.cancel()
        timer = nil
        let old = connection
        connection = nil
        old?.cancel()
        mix?.stop()
        mix = nil
        pending.removeAll()
    }
    private func lost(_ reason: String, again: Bool = true) {
        clear()
        report(reason)
        guard again, !address.isEmpty else { return }
        let work = DispatchWorkItem { [weak self] in self?.dial() }
        retry?.cancel()
        retry = work
        DispatchQueue.main.asyncAfter(deadline: .now()+2, execute: work)
    }
    private func dial() {
        guard !address.isEmpty else { return }
        let tcp = NWProtocolTCP.Options()
        tcp.noDelay = true
        tcp.connectionTimeout = 5
        let c = NWConnection(host: NWEndpoint.Host(address), port: 39474, using: NWParameters(tls: nil, tcp: tcp))
        connection = c
        report("Connecting to Quest…")
        c.stateUpdateHandler = { [weak self] state in
            guard let self, self.connection === c else { return }
            switch state {
            case .ready:
                self.send(Data("JAM2 \(self.code)\n".utf8))
                self.readHello(c)
            case .waiting(let error), .failed(let error):
                self.lost("Check Wi-Fi and the Quest address · \(error.localizedDescription)")
            default: break
            }
        }
        c.start(queue: .main)
    }
    private func readHello(_ c: NWConnection) {
        c.receive(minimumIncompleteLength: 1, maximumLength: 1) { [weak self] data,_,done,error in
            guard let self, self.connection === c else { return }
            guard let byte = data?.first, error == nil else { self.lost("Quest disconnected · reconnecting"); return }
            if byte == 33 { self.lost("Check the pairing code shown in Quest.", again: false); return }
            if byte != 10 {
                guard !done, self.pending.count < 24 else { self.lost("Invalid Quest reply", again: false); return }
                self.pending.append(byte)
                self.readHello(c)
                return
            }
            let header = String(decoding: self.pending, as: UTF8.self).split(separator: " ")
            self.pending.removeAll()
            guard header.count == 2, header[0] == "JAM2", let rate = Int(header[1]), (8000...192000).contains(rate) else {
                self.lost("Unsupported Quest audio format", again: false); return
            }
            do { self.mix = try HeadphoneMix(rate: Double(rate)) }
            catch { self.lost("Mac audio unavailable · \(error.localizedDescription)", again: false); return }
            self.configChange = NotificationCenter.default.addObserver(forName: .AVAudioEngineConfigurationChange,
                object: self.mix?.engine, queue: .main) { [weak self] _ in
                    guard let self, self.connection === c else { return }
                    self.lost("Mac output changed · reconnecting")
                }
            self.showInput(self.keyboard.sourceCount)
            self.send(Data([0xfe, self.keyboard.sourceCount, 0]))
            let timer = DispatchSource.makeTimerSource(queue: .main)
            timer.schedule(deadline: .now()+2, repeating: 2)
            timer.setEventHandler { [weak self] in self?.send(Data([0xf9,0,0])) }
            self.timer = timer
            timer.resume()
            self.readAudio(c)
        }
    }
    private func readAudio(_ c: NWConnection) {
        c.receive(minimumIncompleteLength: 1, maximumLength: 8192) { [weak self] bytes,_,done,error in
            guard let self, self.connection === c else { return }
            if let bytes {
                self.pending.append(bytes)
                while self.pending.count >= 2048 {
                    self.mix?.schedule(Data(self.pending.prefix(2048)))
                    self.pending.removeFirst(2048)
                }
            }
            if done || error != nil { self.lost("Quest disconnected · reconnecting") }
            else { self.readAudio(c) }
        }
    }
    private func send(_ bytes: Data) {
        guard let c = connection else { return }
        c.send(content: bytes, completion: .contentProcessed { [weak self] error in
            if error != nil, self?.connection === c { self?.lost("Connection lost · reconnecting") }
        })
    }
}

private final class MacPianoWindow: NSObject, NSApplicationDelegate {
    let window = NSWindow(contentRect: NSRect(x:0,y:0,width:490,height:270), styleMask:[.titled,.closable,.miniaturizable],
                          backing:.buffered, defer:false)
    let host = NSTextField(string: UserDefaults.standard.string(forKey:"QuestAddress") ?? "")
    let pin = NSSecureTextField(string:"")
    let status = NSTextField(wrappingLabelWithString:"")
    lazy var link = HeadphoneConnection { [weak self] text in self?.status.stringValue = text }
    func applicationDidFinishLaunching(_ note: Notification) {
        window.title = "Jam Piano · Mac Headphones"
        let help = NSTextField(wrappingLabelWithString:"Plug the keyboard into this Mac and select your headphones in Sound settings. In Jam on Quest, choose Settings → Piano connection → Keyboard on computer.")
        host.placeholderString = "Quest Wi-Fi address"
        pin.placeholderString = "8-digit code from Quest"
        let connect = NSButton(title:"Connect",target:self,action:#selector(connectQuest))
        connect.keyEquivalent = "\r"
        let disconnect = NSButton(title:"Disconnect",target:self,action:#selector(disconnectQuest))
        let buttons = NSStackView(views:[connect,disconnect])
        let stack = NSStackView(views:[help,host,pin,buttons,status])
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 10
        stack.translatesAutoresizingMaskIntoConstraints = false
        let view = window.contentView!
        view.addSubview(stack)
        NSLayoutConstraint.activate([stack.leadingAnchor.constraint(equalTo:view.leadingAnchor,constant:22),
                                      stack.trailingAnchor.constraint(equalTo:view.trailingAnchor,constant:-22),
                                      stack.topAnchor.constraint(equalTo:view.topAnchor,constant:22),
                                      host.widthAnchor.constraint(equalTo:stack.widthAnchor),pin.widthAnchor.constraint(equalTo:stack.widthAnchor),
                                      help.widthAnchor.constraint(equalTo:stack.widthAnchor),status.widthAnchor.constraint(equalTo:stack.widthAnchor)])
        window.center()
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps:true)
    }
    @objc func connectQuest() {
        let address = host.stringValue.trimmingCharacters(in:.whitespacesAndNewlines)
        let code = pin.stringValue.trimmingCharacters(in:.whitespacesAndNewlines)
        guard IPv4Address(address) != nil, code.utf8.count == 8, code.utf8.allSatisfy({ (48...57).contains($0) }) else {
            status.stringValue = "Enter the Quest IPv4 address and eight digits shown in Jam."
            return
        }
        UserDefaults.standard.set(address,forKey:"QuestAddress")
        link.start(address:address, code:code)
    }
    @objc func disconnectQuest() { link.stop(); status.stringValue = "Disconnected" }
    func applicationShouldTerminateAfterLastWindowClosed(_ sender:NSApplication) -> Bool { true }
    func applicationWillTerminate(_ notification:Notification) { link.stop() }
}
func runMacPiano() {
    let app = NSApplication.shared
    let delegate = MacPianoWindow()
    app.setActivationPolicy(.regular)
    app.delegate = delegate
    withExtendedLifetime(delegate) { app.run() }
}
