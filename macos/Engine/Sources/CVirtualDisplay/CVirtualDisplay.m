// ScreenSplitter engine - small wrapper around CGVirtualDisplay.
// Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
// Declarations and required values follow Chromium's
// ui/display/mac/test/virtual_display_util_mac.mm (BSD license).

#import "CVirtualDisplay.h"

@interface CGVirtualDisplayMode : NSObject
- (instancetype)initWithWidth:(unsigned int)width height:(unsigned int)height refreshRate:(double)refreshRate;
@end

@interface CGVirtualDisplaySettings : NSObject
@property(strong, nonatomic) NSArray *modes;
@property(nonatomic) unsigned int hiDPI;
@end

@interface CGVirtualDisplayDescriptor : NSObject
@property(nonatomic) unsigned int vendorID;
@property(nonatomic) unsigned int productID;
@property(nonatomic) unsigned int serialNum;
@property(nonatomic) unsigned int serialNumber;
@property(strong, nonatomic) NSString *name;
@property(nonatomic) CGSize sizeInMillimeters;
@property(nonatomic) unsigned int maxPixelsWide;
@property(nonatomic) unsigned int maxPixelsHigh;
@property(nonatomic) CGPoint redPrimary;
@property(nonatomic) CGPoint greenPrimary;
@property(nonatomic) CGPoint bluePrimary;
@property(nonatomic) CGPoint whitePoint;
@property(strong, nonatomic) dispatch_queue_t queue;
@property(copy, nonatomic) void (^terminationHandler)(id, id);
@end

@interface CGVirtualDisplay : NSObject
@property(readonly, nonatomic) unsigned int displayID;
- (instancetype)initWithDescriptor:(CGVirtualDisplayDescriptor *)descriptor;
- (BOOL)applySettings:(CGVirtualDisplaySettings *)settings;
@end

const uint32_t SSVirtualDisplayVendor = 0x4E70;

BOOL SSVirtualDisplayAvailable(void) {
  return NSClassFromString(@"CGVirtualDisplay") && NSClassFromString(@"CGVirtualDisplayDescriptor") &&
         NSClassFromString(@"CGVirtualDisplaySettings") && NSClassFromString(@"CGVirtualDisplayMode");
}

NSObject *SSCreateVirtualDisplay(NSString *name, uint32_t serial, uint32_t width, uint32_t height, uint32_t scale,
                                 double refreshRate, double millimetersPerPixel, dispatch_queue_t queue,
                                 void (^terminated)(void)) {
  if (!SSVirtualDisplayAvailable()) return nil;

  CGVirtualDisplayDescriptor *descriptor = [[NSClassFromString(@"CGVirtualDisplayDescriptor") alloc] init];
  descriptor.queue = queue;
  descriptor.name = name;
  descriptor.whitePoint = CGPointMake(0.3125, 0.3291);
  descriptor.redPrimary = CGPointMake(0.6797, 0.3203);
  descriptor.greenPrimary = CGPointMake(0.2559, 0.6983);
  descriptor.bluePrimary = CGPointMake(0.1494, 0.0557);
  descriptor.maxPixelsWide = width * scale;
  descriptor.maxPixelsHigh = height * scale;
  descriptor.sizeInMillimeters = CGSizeMake(width * scale * millimetersPerPixel, height * scale * millimetersPerPixel);
  // macOS 14+ needs a non-zero vendor and a different serial number per display.
  descriptor.vendorID = SSVirtualDisplayVendor;
  descriptor.productID = 0x5353;
  descriptor.serialNum = serial;
  if ([descriptor respondsToSelector:@selector(setSerialNumber:)]) descriptor.serialNumber = serial;
  descriptor.terminationHandler = ^(id sender, id display) { terminated(); };

  CGVirtualDisplay *display = [[NSClassFromString(@"CGVirtualDisplay") alloc] initWithDescriptor:descriptor];
  if (!display) return nil;

  CGVirtualDisplaySettings *settings = [[NSClassFromString(@"CGVirtualDisplaySettings") alloc] init];
  settings.hiDPI = scale > 1 ? 1 : 0;
  settings.modes = @[ [[NSClassFromString(@"CGVirtualDisplayMode") alloc] initWithWidth:width height:height refreshRate:refreshRate] ];
  if ([display applySettings:settings]) return display;

  // Some macOS versions only accept 60 Hz.
  settings.modes = @[ [[NSClassFromString(@"CGVirtualDisplayMode") alloc] initWithWidth:width height:height refreshRate:60] ];
  return [display applySettings:settings] ? display : nil;
}

CGDirectDisplayID SSVirtualDisplayID(NSObject *display) {
  return ((CGVirtualDisplay *)display).displayID;
}
