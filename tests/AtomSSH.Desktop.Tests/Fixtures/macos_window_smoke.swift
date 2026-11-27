// Run on the logged-in macOS CI desktop against the published executable.
import AppKit
import CoreGraphics
import Foundation
import Darwin

func exerciseWindow(_ binary: URL) throws {
    let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
    defer { try? FileManager.default.removeItem(at: folder) }

    let process = Process()
    process.executableURL = binary
    var env = ProcessInfo.processInfo.environment
    env["AtomSSH__DataDirectory"] = folder.path
    process.environment = env
    try process.run()
    defer {
        if process.isRunning {
            process.terminate()
            for _ in 0..<30 where process.isRunning { Thread.sleep(forTimeInterval: 0.1) }
            if process.isRunning { kill(process.processIdentifier, SIGKILL) }
            process.waitUntilExit()
        }
    }

    for _ in 0..<200 {
        let windows = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] ?? []
        let shown = windows.contains { entry in
            guard let pid = entry[kCGWindowOwnerPID as String] as? Int32,
                  pid == process.processIdentifier,
                  (entry[kCGWindowLayer as String] as? Int) == 0,
                  let bounds = entry[kCGWindowBounds as String] as? [String: Any] else { return false }
            return (bounds["Width"] as? Double ?? 0) >= 600 && (bounds["Height"] as? Double ?? 0) >= 400
        }
        if shown { print("Published macOS app opened its native main window"); return }
        guard process.isRunning else { throw NSError(domain: "AtomSSH.WindowSmoke.Exited", code: Int(process.terminationStatus)) }
        Thread.sleep(forTimeInterval: 0.1)
    }
    throw NSError(domain: "AtomSSH.WindowSmoke.NoMainWindow", code: 1)
}

try exerciseWindow(URL(fileURLWithPath: CommandLine.arguments[1]))
