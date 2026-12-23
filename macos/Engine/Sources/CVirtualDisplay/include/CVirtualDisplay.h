// ScreenSplitter engine - small wrapper around CGVirtualDisplay.
// Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
// CGVirtualDisplay is a private CoreGraphics class (also used by Chromium's
// tests, DeskPad, BetterDisplay ...). It is looked up at runtime, so a macOS
// version without it leads to a readable error instead of a crash at launch.

#import <CoreGraphics/CoreGraphics.h>
#import <Foundation/Foundation.h>

NS_ASSUME_NONNULL_BEGIN

/// True if this macOS version offers virtual displays.
FOUNDATION_EXPORT BOOL SSVirtualDisplayAvailable(void);

/// Vendor id of all displays created by ScreenSplitter ("SSP").
FOUNDATION_EXPORT const uint32_t SSVirtualDisplayVendor;

/// Creates a virtual display with exactly one mode. It exists as long as the
/// returned object is retained and the process runs.
/// @param width  size in points
/// @param scale  1 or 2 (Retina)
FOUNDATION_EXPORT NSObject *_Nullable SSCreateVirtualDisplay(NSString *name, uint32_t serial, uint32_t width, uint32_t height,
                                                             uint32_t scale, double refreshRate, double millimetersPerPixel,
                                                             dispatch_queue_t queue, void (^terminated)(void));

FOUNDATION_EXPORT CGDirectDisplayID SSVirtualDisplayID(NSObject *display);

NS_ASSUME_NONNULL_END
