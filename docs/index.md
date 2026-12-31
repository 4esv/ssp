# ssp

ssp is a free and open source guitar pedal builder for the browser and the CLI.
Draw a pedal in the [web app](https://ssp.aesv.io), write it as a text file, or [connect an agent](cli.md#ssp-mcp).
All three use the [SpiceSharp](https://github.com/SpiceSharp/SpiceSharp) engine.

If this is new to you, [draw your first pedal](web.md#draw-your-first-pedal) in the browser. You install nothing.

The command line tool and its file formats are stable from version 1.0.0. See the [releases](https://github.com/4esv/ssp/releases).

## Install

You need the .NET 10 SDK.

```sh
git clone https://github.com/4esv/ssp.git
cd ssp
dotnet pack src/Ssp.Cli -c Release -o artifacts
dotnet tool install --global ssp --add-source artifacts
ssp --version
```

The package contains the tool only. The models and the sample audio are in the repository.
They are not in the package.
Download one model into the same folder as your netlist:

```sh
curl -fsSLO https://raw.githubusercontent.com/4esv/ssp/main/models/opamp-tl072.cir
```

Write this line in your netlist:

```spice
.include opamp-tl072.cir
```

A `.include` path is relative to the netlist file. See [Models](../models/README.md).

If .NET comes from Homebrew, `ssp` can fail. The error starts with:

```text
You must install or update .NET to run this application.
```

It also says `Framework: 'Microsoft.NETCore.App', version '10.0.0'`.
The system can find an old .NET in another folder first.
Set `DOTNET_ROOT` and run it again:

```sh
export DOTNET_ROOT="$(brew --prefix dotnet)/libexec"
```

## Five-minute tour

Run these commands from the root of the repository.

1. Run a circuit. `ssp run` prints the DC voltages, the small-signal (AC) frequency response, and the impedances.
   An AC analysis is linear, so it does not show clipping.

   ```sh
   ssp run circuits/fixtures/rc-lowpass.cir
   ```

2. Change a part with `--set`. Or run one part at several values with `sweep`.

   ```sh
   ssp run circuits/fixtures/rc-lowpass.cir --set R1=4k7
   ssp sweep circuits/fixtures/rc-lowpass.cir --set R1=1k,4k7,10k
   ```

3. Render audio through a circuit. `render` is a transient analysis. Use it to hear and measure clipping.

   ```sh
   ssp render circuits/library/fuzz-transistor-diode.cir --in src/Ssp.Web/Audio/riff.wav --out fuzz.wav
   ```

4. Open the web app at <https://ssp.aesv.io>. Draw a circuit, press Run, and play a clip through it.

## Documentation

- [Web app](web.md): draw a circuit, run it and play a clip through it.
- [CLI reference](cli.md): every command and option.
- [File format](file-format.md): netlists, ssp directives and layout files.
- [Models](../models/README.md): the bundled device models and how to use them.

## License

MIT. See [LICENSE](../LICENSE).
