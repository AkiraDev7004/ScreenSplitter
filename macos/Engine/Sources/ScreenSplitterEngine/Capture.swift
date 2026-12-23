// ScreenSplitter engine - picture of one virtual display.
// Copyright (c) 2026 ScreenSplitter contributors. MIT License.
import CoreMedia
import CoreVideo
import EngineCore
import Foundation
import ScreenCaptureKit

final class CaptureStream: NSObject, SCStreamOutput, SCStreamDelegate {
    private let display: SCDisplay
    private let configuration: SCStreamConfiguration
    private let queue: DispatchQueue
    private var stream: SCStream?

    /// Called on the main thread with every new picture (GPU surface, nothing is copied).
    var onFrame: ((CVPixelBuffer) -> Void)?
    /// Called on the main thread when macOS ended the capture.
    var onStop: ((Error) -> Void)?

    init(display: SCDisplay, pixelWidth: Int, pixelHeight: Int, refreshHz: Int) {
        self.display = display
        queue = DispatchQueue(label: "capture.\(display.displayID)", qos: .userInteractive)
        configuration = SCStreamConfiguration()
        configuration.width = pixelWidth
        configuration.height = pixelHeight
        configuration.pixelFormat = kCVPixelFormatType_32BGRA
        // Twice the refresh rate: the display itself is the limit. The exact rate
        // would drop frames that arrive a little early.
        configuration.minimumFrameInterval = CMTime(value: 1, timescale: CMTimeScale(refreshHz * 2))
        configuration.queueDepth = 4
        configuration.showsCursor = true
        super.init()
    }

    func start(_ completion: @escaping (Error?) -> Void) {
        let stream = SCStream(filter: SCContentFilter(display: display, excludingWindows: []), configuration: configuration, delegate: self)
        do { try stream.addStreamOutput(self, type: .screen, sampleHandlerQueue: queue) } catch { completion(error); return }
        self.stream = stream
        stream.startCapture { error in DispatchQueue.main.async { completion(error) } }
    }

    func stream(_ stream: SCStream, didOutputSampleBuffer sampleBuffer: CMSampleBuffer, of type: SCStreamOutputType) {
        // Idle frames (nothing changed) carry no picture.
        guard type == .screen, sampleBuffer.isValid,
              let info = (CMSampleBufferGetSampleAttachmentsArray(sampleBuffer, createIfNecessary: false) as? [[SCStreamFrameInfo: Any]])?.first,
              let status = info[.status] as? Int, SCFrameStatus(rawValue: status) == .complete,
              let picture = CMSampleBufferGetImageBuffer(sampleBuffer) else { return }
        DispatchQueue.main.async { [weak self] in self?.onFrame?(picture) }
    }

    func stream(_ stream: SCStream, didStopWithError error: Error) {
        DispatchQueue.main.async { [weak self] in self?.onStop?(error) }
    }

    /// Brightness of the marker cells (a strip across the full width at the top).
    static func markerLuminance(_ picture: CVPixelBuffer, stripHeight: Int) -> [Int] {
        CVPixelBufferLockBaseAddress(picture, .readOnly)
        defer { CVPixelBufferUnlockBaseAddress(picture, .readOnly) }
        guard let base = CVPixelBufferGetBaseAddress(picture) else { return [] }
        let width = CVPixelBufferGetWidth(picture), height = CVPixelBufferGetHeight(picture), row = CVPixelBufferGetBytesPerRow(picture)
        let y = min(stripHeight / 2, height - 1)
        return (0..<Marker.cells).map { cell in
            let center = (2 * cell + 1) * width / (2 * Marker.cells)
            var sum = 0
            for x in (center - 2)...(center + 2) {
                let pixel = base.advanced(by: y * row + x * 4).assumingMemoryBound(to: UInt8.self)
                sum += (Int(pixel[0]) + 4 * Int(pixel[1]) + 2 * Int(pixel[2])) / 7
            }
            return sum / 5
        }
    }
}
