#import <Foundation/Foundation.h>
#import <QuartzCore/QuartzCore.h>
#import "UnityAppController.h"
#import "UnityAppController+Rendering.h"

// How warm iOS says the phone is: 0 normal, 1 fair, 2 serious, 3 critical.
extern "C" int StrifeHeat() { return (int)[NSProcessInfo processInfo].thermalState; }

// Milliseconds between frames that iOS is offering, whatever we asked for.
extern "C" float StrifePace()
{
    CADisplayLink* link = GetAppController().unityDisplayLink;
    return link ? (float)((link.targetTimestamp - link.timestamp) * 1000) : 0;
}
extern "C" int StrifeAsked() { return (int)GetAppController().unityDisplayLink.preferredFramesPerSecond; }
