# CLI reference

`ssp` has four commands: `run`, `sweep`, `render` and `mcp`.
`ssp --help` lists them. `ssp --version` prints the version of ssp and of each library that it uses.
The examples run from the root of the repository.

## Install

See [Install](index.md#install) and [Install problems](index.md#install-problems).

## Exit codes

| Code | Meaning |
|---|---|
| 0 | The command finished. For `run` and `sweep`, no diagnostic has the severity error. |
| 1 | An error. A file is missing, an option is wrong, a value is not a number, a diagnostic has the severity error, or a render fails. |

An error prints one line on standard error. The exception is a circuit with errors: `run` and `sweep` print
the report, and `render` prints one line for each error, with the line number in the netlist.

## Number syntax

`--set` takes SPICE numbers. The text is not case sensitive.

| Form | Example | Value |
|---|---|---|
| Plain number | `10000`, `0.5`, `1e3` | The number. |
| Number and suffix | `10k`, `100n`, `5m` | The number times the scale of the suffix. |
| Position form | `4k7`, `2u2`, `1meg5` | The suffix marks the decimal point. `4k7` is 4.7k (4700). |

| Suffix | Scale |
|---|---|
| `t` | 1e12 |
| `g` | 1e9 |
| `meg` | 1e6 |
| `k` | 1e3 |
| `m` | 1e-3 (milli, not mega) |
| `u` | 1e-6 |
| `n` | 1e-9 |
| `p` | 1e-12 |
| `f` | 1e-15 |
| `mil` | 25.4e-6 |

A unit word after the number and the suffix is valid: `ohm`, `r`, `f`, `h`, `v`, `a`, `s`, `hz`, or the full
word, for example `farad`. The netlist reader accepts the same words. Thus `10kohm` is 10000, and `47nF` is 47e-9.

The suffix can replace the decimal point. Thus `4k7` is 4700, `4R7` is 4.7 and `4u7` is 4.7e-6. Only in this
form, a capital `M` is mega: `2M2` is 2.2e6. The signs `µ` and `Ω` are valid also.

Other letters after the number are not valid. `--set R1=10x` and `--set R1=abc` give an error. In a netlist,
letters that are not a unit give a warning and the run goes on, for example
`C1 has the value 10x. ssp reads it as 10000000. The letters 'x' are not a unit.`

A `--set` changes a resistor, a capacitor, an inductor, or the DC value of a voltage or current source.
Any other part gives the error "Part X does not support a value override." A reference that is not in the
circuit gives "Unknown part reference X."

## ssp run

```
ssp run <file> [--json] [--set REF=VALUE]...
```

| Option | Meaning |
|---|---|
| `<file>` | The netlist. A relative `.include` path resolves against the folder of this file. |
| `--json` | Print the result as JSON. See [JSON output](#json-output). |
| `--set REF=VALUE` | Set a part value before the run. Use it again for more parts. |

`run` makes three small-signal analyses around the operating point:

- **Operating point.** The DC voltage of each node, the current of each voltage source, and the power of each device.
- **Frequency response.** The gain and phase of each node, from 10 Hz to 100 kHz, 10 points for each decade.
  The report shows one point for each decade.
- **Impedance.** The input and output impedance, over the same range.

Each analysis is linear, and the signal is small, so a clipper does not clip.
To hear or measure clipping, use [`ssp render`](#ssp-render).

```sh
ssp run circuits/fixtures/rc-lowpass.cir
ssp run circuits/fixtures/rc-lowpass.cir --set R1=4k7 --set C1=47n
```

The first command prints a report with the sections Summary, Voltages, Response, Impedances and Diagnostics.
The Summary gives the peak of the output node and each frequency where it is 3 dB below the peak:

```
Summary
  The run completed all analyses.
  There are no errors and no warnings.
  Node out peaks at 0.00 dB at 10.0 Hz.
  Node out is 3 dB below its peak at 1.59 kHz.
```

The sweep has 10 points in each decade. The run measures more points around the peak and around each corner.
Thus these values are accurate for a resonance or a notch that is narrower than the distance between two points of the sweep.

A circuit with an error stops before the analyses. The report says "Not computed." and the command exits with 1:

```sh
ssp run circuits/fixtures/diag-no-ground.cir # rc=1
ssp run circuits/fixtures/rc-lowpass.cir --set R1=abc # rc=1
```

## ssp sweep

```
ssp sweep <file> --set REF=VALUE,VALUE,... [--json]
```

| Option | Meaning |
|---|---|
| `<file>` | The netlist. |
| `--set REF=VALUE,VALUE,...` | Required. The part and a list of values. Use one `--set`. |
| `--json` | Print the series as JSON. |

`sweep` runs the analyses of `run` once for each value. The text output has one report for each value,
headed by a line such as `R1 = 4k7`. The command exits with 1 if a run has a diagnostic with the severity error.

```sh
ssp sweep circuits/fixtures/rc-lowpass.cir --set R1=1k,4k7,10k
```

## ssp render

```
ssp render <file> --in <in.wav> --out <out.wav> [--oversample N] [--ir <ir.wav>]
```

| Option | Meaning |
|---|---|
| `<file>` | The netlist to render through. |
| `--in` | Required. The input WAV file. |
| `--out` | Required. The output WAV file. The folder must exist. The render replaces a file with that name, also the input file. The netlist and the `--ir` file give an error. |
| `--oversample N` | The number of solver steps for each sample. The default is 1. The value must be 1 or more. A higher value is slower and follows fast edges more closely. With 2 or more, a low-pass filter removes the output above half of the sample rate, so fewer harmonics of a clipper fold back into the audio. |
| `--ir <ir.wav>` | An impulse response, for example a speaker cabinet. The output is convolved with its first channel. It must have the same sample rate as the input. |

`render` is a transient analysis. It feeds the samples of the input to the `ssp:input` node and records the
voltage of the `ssp:output` node (or `out`). A netlist with no `ssp:input` line gives an error. `run` does not
need that line, so a netlist can work with `run` and stop `render`.
The nonlinear parts work, so a clipper clips. Each channel is rendered on its own. The output is a 24-bit WAV
file with the sample rate and the length of the input. `render` runs the same checks as `run`.

`render` prints the file, its length and its peak, then the warnings:

```
Wrote /home/me/ssp/fuzz.wav: 2.00 s, 1 channel, 44100 Hz. The peak is 66.8 % of full scale.
```

A sample of 1.0, the largest value of a WAV file, is 1 V at the input and at the output. The file cannot hold a higher voltage, so `render` cuts it and gives a warning. Turn down the
volume control of the circuit to prevent this. A render to a path in `/dev`, for example `/dev/stdout`, prints no text.

The input and the impulse response have these limits:

- The render starts with the circuit at rest: the supply is on, and each capacitor has its charge. A silent start is silent.
  The rest state takes the first input sample as a DC level. Start the input file with a short silence.
- With `--ir`, the output has the length of the input. The end of the impulse response after the last sample is cut.

```sh
ssp render circuits/library/fuzz-transistor-diode.cir --in src/Ssp.Web/Audio/riff.wav --out fuzz.wav
ssp render circuits/library/fuzz-transistor-diode.cir --in src/Ssp.Web/Audio/riff.wav --out fuzz-cab.wav --ir models/ir/cab-1x12.wav
```

The folder `src/Ssp.Web/Audio` has sample clips. `models/ir/cab-1x12.wav` is a cabinet impulse response.
Use a 16-bit or 24-bit WAV file of your own. This command downloads a sample clip into the current folder:

```sh
curl -fsSLO https://raw.githubusercontent.com/4esv/ssp/main/src/Ssp.Web/Audio/riff.wav
```

## ssp mcp

```
ssp mcp
```

`mcp` serves ssp to an agent over the Model Context Protocol. It reads requests on standard input and writes
replies on standard output. No other transport exists. An MCP client starts it; do not run it by hand.

| Tool | Arguments | Same as |
|---|---|---|
| `guide` | None | The netlist rules in [File format](file-format.md) and the model tables in [Models](../models/README.md) |
| `library` | `name` (optional), `folder` (optional) | No command. See below. |
| `explain` | `file`, `set` (list, optional) | `ssp run` (the text report) |
| `run` | `file`, `set` (list, optional), `nodes` (list, optional) | `ssp run --json`, for fewer nodes |
| `sweep` | `file`, `set` (`REF=V1,V2,...`), `nodes` (list, optional) | `ssp sweep --json`, for fewer nodes |
| `render` | `file`, `input`, `output`, `oversample` (optional), `ir` (optional) | `ssp render` |

`run` and `sweep` give the frequency response of the input and output nodes only, and leave out the nodes and
parts inside a subcircuit. This keeps a result small. `nodes` names other nodes, for example `["c1", "out"]`.
`["all"]` gives the full JSON of the command.

`library` holds the library circuits, the model files, a sample riff and a cabinet impulse response. With no
arguments it lists them. `name` gives the text of one file. `name` and `folder` save a copy in that folder. It does
not replace a file. An agent can thus include a model and render a riff with only the installed tool.

A relative path starts at the folder where the client started ssp. Tell the agent to use absolute paths.

`render` answers with the peak, the RMS and four frequency bands of the input and the output. An agent cannot listen
to the file, so it compares these numbers. The output of a circuit that gives more than 1 V has cut peaks in the file, and
the answer says so.

### Connect a client

1. [Install](index.md#install) ssp. Run `ssp --version` to make sure that the command works.
2. Open the MCP configuration of the client. The documents of the client say where it is. Many clients also have a page
   for it in their settings.
3. Add this entry. If the file already has `mcpServers`, add only the `ssp` line inside it.

   ```json
   {
     "mcpServers": {
       "ssp": { "command": "ssp", "args": ["mcp"] }
     }
   }
   ```

4. Start the client again. It must list the ssp tools, for example `explain` and `render`.
5. Ask for something, for example:

   ```text
   Use ssp. Save the library circuit fuzz-transistor-diode and the sample riff in /Users/me/pedals.
   Make the circuit less muddy in the low end, render the riff through it and compare the levels.
   ```

An application that you start from a desktop often does not read the `PATH` of your shell. If the client does not find
`ssp`, give the full path of the command. On macOS and Linux, it is `.dotnet/tools/ssp` in your home folder. On Windows, it
is `.dotnet\tools\ssp.exe` in your user folder. If .NET comes from Homebrew, also set `DOTNET_ROOT`:

```json
{
  "mcpServers": {
    "ssp": {
      "command": "/Users/me/.dotnet/tools/ssp",
      "args": ["mcp"],
      "env": { "DOTNET_ROOT": "/opt/homebrew/opt/dotnet/libexec" }
    }
  }
}
```

`brew --prefix dotnet` prints the first part of the `DOTNET_ROOT` path.

## JSON output

`ssp run --json` prints one object. The JSON Schema is [schema/run-result.schema.json](schema/run-result.schema.json).

| Field | Meaning |
|---|---|
| `$schema`, `schemaVersion` | The version of the schema. |
| `operatingPoint` | `nodeVoltages` (V), `sourceCurrents` (A) and `devicePowers` (W), each keyed by name. `null` if the run stopped earlier. |
| `frequencyResponse` | `frequencies` (Hz), and `magnitudeDb` and `phaseDegrees` for each node. `null` if the run stopped earlier. |
| `impedance` | `frequencies` (Hz), and `input` and `output` as `{ "re", "im" }` in ohms. `null` if the run stopped earlier. |
| `diagnostics` | A list of `{ "severity", "message", "line" }`. The severity is `info`, `warning` or `error`. |
| `timingsMs` | The time of each section in milliseconds. |

A value that is not finite is `null`.

`ssp sweep --json` prints `{ "part": "R1", "series": [...] }`. Each item of `series` has `value` (the text
that you gave), `number` (the value in SI units) and `result` (a run result as above).

```sh
ssp run circuits/fixtures/rc-lowpass.cir --json
ssp sweep circuits/fixtures/rc-lowpass.cir --set R1=1k,4k7 --json
```

## Problems

| Message | Cause and fix |
|---|---|
| You must install or update .NET to run this application. | .NET is from Homebrew, and the system found an old .NET in another folder first. Set `DOTNET_ROOT`. See [Install problems](index.md#install-problems). |
| File X does not exist. | The path is wrong. |
| X is not a netlist. | The file is audio or another file that is not text. Put the netlist before the options, and the audio after `--in`. |
| Cannot read X: Not a WAV file. | The file has another format, for example MP3. Save it as a 16-bit or 24-bit WAV file. |
| Cannot read X: Unsupported WAV format. | Save the audio as a 16-bit or 24-bit PCM WAV file, mono or stereo. |
| The netlist has no ssp:input line. | Add a line such as `* ssp:input in` with the node where the guitar goes in. |
| The netlist has no ssp:output line and no node 'out'. | Add a line such as `* ssp:output n3` with the node that you hear. |
| Override 'X' must have the form REF=VALUE. | Write `--set R1=4k7`. |
| Override 'X' has a value that is not a SPICE number. | See [Number syntax](#number-syntax). |
| Unknown part reference X. | The circuit has no part with that name. |
| Oversample N must be 1 or more. | Use `--oversample 1` or more. |
