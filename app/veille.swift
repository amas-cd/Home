// Home (en arrière-plan) : lancé à l'ouverture de session (LaunchAgent fr.anas.home.veille), invisible. Quand une manette se connecte
// (Bluetooth ou USB : un appareil HID manette / joystick), il ouvre Home s'il n'est pas déjà ouvert, seulement si quelqu'un est devant le
// Mac (écran allumé, session déverrouillée ; juste après un réveil, il faut presser un bouton) et si aucun jeu n'est devant. Désactivé par le fichier
// ~/Library/Application Support/Salon/veille-off (Home → Menu → Avancé).
import AppKit
import IOKit.hid

let debut = Date()
var dernier = Date.distantPast
var attente = Date.distantPast   // une manette est apparue juste après un réveil : Home attend une pression pour s'ouvrir

/// Secondes depuis le dernier réveil du Mac, réveils d'entretien compris (ceux où l'écran reste éteint)
func depuisReveil() -> TimeInterval {
    var t = timeval(), n = MemoryLayout<timeval>.size
    guard sysctlbyname("kern.waketime", &t, &n, nil, 0) == 0, t.tv_sec > 0 else { return .infinity }
    return Date().timeIntervalSince1970 - (Double(t.tv_sec) + Double(t.tv_usec) / 1e6)
}
/// Quelqu'un est devant le Mac : écran allumé, session ouverte et pas verrouillée
func present() -> Bool {
    if CGDisplayIsAsleep(CGMainDisplayID()) != 0 { return false }
    guard let d = CGSessionCopyCurrentDictionary() as? [String: Any] else { return false }
    return d["CGSSessionScreenIsLocked"] as? Bool != true && d["kCGSSessionOnConsoleKey"] as? Bool != false
}

/// Un jeu ou un émulateur est devant : les jeux que Home connaît, et toute app que son éditeur range dans les jeux (Dolphin…).
/// On y joue sans Home : brancher la manette ou presser un bouton ne doit pas ouvrir Home par-dessus.
func jeuDevant() -> Bool {
    guard let a = NSWorkspace.shared.frontmostApplication else { return false }
    if let id = a.bundleIdentifier, ["org.nxnative.", "org.macnativegames.", "com.zagrios.obelisk.game."].contains(where: { id.hasPrefix($0) }) { return true }
    let cat = a.bundleURL.flatMap { Bundle(url: $0)?.object(forInfoDictionaryKey: "LSApplicationCategoryType") as? String } ?? ""
    return cat.contains("games")
}
/// `appui` : un bouton vient d'être pressé. Sinon c'est une manette qui apparaît, ce qui ne prouve pas que quelqu'un est là :
/// la nuit, le Mac se réveille seul toutes les 15 minutes environ pour son entretien, une manette branchée réapparaît à chaque fois,
/// et Home s'ouvrait pendant qu'on dormait. Dans les 90 s qui suivent un réveil, seule une vraie pression ouvre Home.
/// Une pression ne sert qu'à ça : confirmer une manette apparue au réveil. Hors de ce cas elle n'ouvre rien, sinon Home, une fois
/// quitté, revenait à chaque bouton pressé (en jouant dans une autre app, ou juste après l'avoir fermé).
func ouvrirHome(appui: Bool) {
    // les manettes déjà branchées au démarrage arrivent dans les premières secondes : pas d'ouverture pour elles
    guard Date().timeIntervalSince(debut) > 4, Date().timeIntervalSince(dernier) > 8 else { return }
    guard present() else { return }
    if appui { guard Date().timeIntervalSince(attente) < 120 else { return } }
    else if depuisReveil() <= 90 { attente = Date(); return }
    if FileManager.default.fileExists(atPath: NSHomeDirectory() + "/Library/Application Support/Salon/veille-off") { return }
    if NSWorkspace.shared.runningApplications.contains(where: { $0.bundleIdentifier == "fr.anas.salon" }) { return }
    if jeuDevant() { return }
    dernier = Date(); attente = .distantPast
    let c = NSWorkspace.OpenConfiguration(); c.activates = true
    NSWorkspace.shared.openApplication(at: URL(fileURLWithPath: "/Applications/Home.app"), configuration: c) { _, _ in }
}

let manager = IOHIDManagerCreate(kCFAllocatorDefault, IOOptionBits(kIOHIDOptionsTypeNone))
let criteres: [[String: Any]] = [kHIDUsage_GD_Joystick, kHIDUsage_GD_GamePad, kHIDUsage_GD_MultiAxisController].map {
    [kIOHIDDeviceUsagePageKey as String: kHIDPage_GenericDesktop, kIOHIDDeviceUsageKey as String: $0] as [String: Any]
}
IOHIDManagerSetDeviceMatchingMultiple(manager, criteres as CFArray)
IOHIDManagerRegisterDeviceMatchingCallback(manager, { _, _, _, _ in DispatchQueue.main.async { ouvrirHome(appui: false) } }, nil)
// les boutons seulement (pas les sticks ni le gyroscope, qui bougent tout seuls) : une pression, c'est quelqu'un
IOHIDManagerSetInputValueMatching(manager, [kIOHIDElementUsagePageKey as String: kHIDPage_Button] as CFDictionary)
IOHIDManagerRegisterInputValueCallback(manager, { _, _, _, v in if IOHIDValueGetIntegerValue(v) != 0 { DispatchQueue.main.async { ouvrirHome(appui: true) } } }, nil)
IOHIDManagerScheduleWithRunLoop(manager, CFRunLoopGetMain(), CFRunLoopMode.defaultMode.rawValue)
IOHIDManagerOpen(manager, IOOptionBits(kIOHIDOptionsTypeNone))
let app = NSApplication.shared
app.setActivationPolicy(.prohibited)
app.run()
