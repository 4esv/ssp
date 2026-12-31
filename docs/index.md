# ssp

ssp is a free and open source guitar pedal builder for the browser and the CLI.
Draw a pedal in the [web app](https://ssp.aesv.io), write it as a text file, or [connect an agent](cli.md#ssp-mcp).
All three use the [SpiceSharp](https://github.com/SpiceSharp/SpiceSharp) engine.

If this is new to you, [draw your first pedal](web.md#draw-your-first-pedal) in the browser. You install nothing.

The command line tool and its file formats are stable from version 1.0.0. See the [releases](https://github.com/4esv/ssp/releases).

## Install

You need git and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), version 10.0.401 or later.
`dotnet --list-sdks` prints the versions that you have.

```sh
git clone https://github.com/4esv/ssp.git
cd ssp
dotnet pack src/Ssp.Cli -c Release -o artifacts
dotnet tool install --global ssp --add-source artifacts
ssp --version
```

The last command prints the version of ssp and of its libraries.

### Install problems

**A compatible .NET SDK was not found.** Your SDK is older than 10.0.401. The error names the version that ssp needs.
Install a newer .NET 10 SDK.

**The shell does not find `ssp`.** The folder of the .NET tools is not on your `PATH`. Add it for this terminal:

```sh
export PATH="$PATH:$HOME/.dotnet/tools"
```

Put the same line in the profile of your shell to keep it. On Windows, open a new terminal.

**You must install or update .NET to run this application.** This can occur when .NET comes from Homebrew.
The error also says `Framework: 'Microsoft.NETCore.App', version '10.0.0'`.
The system can find an old .NET in another folder first. Set `DOTNET_ROOT` and run it again:

```sh
export DOTNET_ROOT="$(brew --prefix dotnet)/libexec"
```

**Tool 'ssp' is already installed.** The installed tool did not change. To replace it, remove it first:

```sh
dotnet tool uninstall --global ssp
dotnet tool install --global ssp --add-source artifacts
```

## Five-minute tour

Run these commands from the root of the repository.

1. Run a circuit. `ssp run` prints the DC voltages, the small-signal (AC) frequency response, and the impedances.
   An AC analysis is linear, so it does not show clipping.

   ```sh
   ssp run circuits/fixtures/rc-lowpass.cir
   ```

   The file is a netlist: a text file with one part on each line.
   Read the Summary first. This circuit is a treble cut. It passes low notes and is 3 dB down at 1.59 kHz.

2. Change a part with `--set`. Or run one part at several values with `sweep`.

   ```sh
   ssp run circuits/fixtures/rc-lowpass.cir --set R1=4k7
   ssp sweep circuits/fixtures/rc-lowpass.cir --set R1=1k,4k7,10k
   ```

3. Render audio through a circuit. `render` is a transient analysis. Use it to hear and measure clipping.

   ```sh
   ssp render circuits/library/fuzz-transistor-diode.cir --in src/Ssp.Web/Audio/riff.wav --out fuzz.wav
   ```

   Play `fuzz.wav` in any audio player. Play `src/Ssp.Web/Audio/riff.wav` to compare it with the clean guitar.
   The folder `circuits/library` has more pedals.

4. Open the web app at <https://ssp.aesv.io>. Draw a circuit, press Run, and play a clip through it.

## Write your own circuit

1. Save this text as `my-pedal.cir` in the root of the repository. It is a treble cut, like a tone knob turned down:

   ```spice
   My first pedal
   * ssp:input in
   * ssp:output out
   V1 in 0 DC 0 AC 1
   R1 in out 4.7k
   C1 out 0 100n
   .end
   ```

   - The first line is the title. ssp does not read a part from it.
   - `V1` stands for the guitar.
   - A part line has a name, the nodes that the part connects to, and a value or a model.
   - The first letter of the name is the type: `R` resistor, `C` capacitor, `D` diode, `V` voltage source.
   - Node `0` is ground. Each circuit needs it.
   - `ssp:input` names the node where the guitar goes in. `ssp:output` names the node that you hear.

2. Run it, then render a clip through it:

   ```sh
   ssp run my-pedal.cir
   ssp render my-pedal.cir --in src/Ssp.Web/Audio/riff.wav --out my-pedal.wav
   ```

   The Summary says that `out` is 3 dB below its peak at 336 Hz. The clip in `my-pedal.wav` has less treble.

3. Change `100n` to `10n` in the file and do step 2 again. More treble passes.

[File format](file-format.md) has the full syntax.

### Models outside the repository

The package contains the tool only. The models and the sample audio are in the repository.
If your netlist is in another folder, download the model into the same folder as your netlist:

```sh
curl -fsSLO https://raw.githubusercontent.com/4esv/ssp/main/models/opamp-tl072.cir
```

Write this line in your netlist:

```spice
.include opamp-tl072.cir
```

A `.include` path is relative to the netlist file. See [Models](../models/README.md).

## Documentation

- [Web app](web.md): draw a circuit, run it and play a clip through it.
- [CLI reference](cli.md): every command and option.
- [File format](file-format.md): netlists, ssp directives and layout files.
- [Models](../models/README.md): the bundled device models and how to use them.

## License

MIT. See [LICENSE](../LICENSE).
