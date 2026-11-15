# Third-party notices

## Microsoft Windows-driver-samples – IndirectDisplay (IddSampleDriver)

The structure of the ScreenSplitter IddCx driver (`src/Driver/ScreenSplitterIdd`)
– driver entry, IddCx callback wiring, swap-chain processing thread and mode
helpers – is derived from Microsoft's Indirect Display Driver sample:
<https://github.com/microsoft/Windows-driver-samples/tree/main/video/IndirectDisplay>

```
The MIT License (MIT)
Copyright (c) Microsoft Corporation

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

## Build-time dependencies (not redistributed in source form)

* Microsoft Windows Driver Kit / Windows SDK NuGet packages (`Microsoft.Windows.WDK.x64`,
  `Microsoft.Windows.SDK.CPP`) – used to compile the driver. Their license terms
  apply to the build tools; the compiled driver links only against the UMDF/IddCx stub libraries.
* .NET 8 runtime (self-contained in the release build) – MIT License, © .NET Foundation.
* Inno Setup – used to build the installer, © Jordan Russell & Martijn Laan.
