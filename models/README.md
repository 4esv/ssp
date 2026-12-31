# Models

This folder holds the device models. Each model is written from datasheet values (clean-room rule).

## Provenance header

Each model file starts with these comment lines:

```spice
* provenance: <datasheet title>, <manufacturer>, <datasheet URL>
* fit: <the datasheet points that the parameters match>
* author: <name>
* license: MIT
```

A model file without this header fails review.

## Model files

The name is the value after `.model` or `.subckt`.

| File | What it is | Model or subcircuit | Pin order | Source |
| --- | --- | --- | --- | --- |
| `models/bjts.lib` | Two silicon NPN small-signal transistors, the 2N3904 and the 2N5088. | `Q2N3904`, `Q2N5088` | — | 2N3904 datasheet, onsemi; 2N5088 datasheet, onsemi. |
| `models/bjts-ge.lib` | The 2N404 germanium PNP transistor, with leakage. | `Q2N404` | — | 2N404 datasheet, no maker on the sheet. The typical `VBE` and leakage are UNVERIFIED. |
| `models/bjts-lownoise.lib` | Two high-gain, low-noise NPN transistors, the MPSA18 and the BC549C. | `QMPSA18`, `QBC549C` | — | MPSA18 datasheet, onsemi; BC546 to BC550 datasheets, onsemi. |
| `models/bjts-pnp.lib` | The 2N3906 silicon PNP transistor. | `Q2N3906` | — | 2N3906 datasheet, onsemi. |
| `models/darlington-mpsa13.cir` | The MPSA13 NPN Darlington transistor. | `MPSA13` | `c b e` | MPSA13 datasheet, Fairchild. |
| `models/diodes-si.lib` | The 1N4148 silicon switching diode. The part id `1N914` uses it too. | `1N4148` | — | 1N4148 datasheet, Vishay (document 81857). |
| `models/diodes.lib` | A 5.1 V and a 9.1 V Zener diode, and a small-signal Schottky diode. | `DZ_5V1`, `DZ_9V1`, `DSCHOTTKY` | — | BZX79 series datasheet, Philips. The Schottky values are generic and UNVERIFIED. |
| `models/diodes-ge.lib` | The 1N34A germanium diode. | `1N34A` | — | 1N34A datasheets, BKC and Micro Commercial Components. The typical forward voltage is UNVERIFIED. |
| `models/diodes-schottky.lib` | The BAT41 small-signal Schottky diode. | `BAT41` | — | BAT41 datasheet, Vishay (document 85659). |
| `models/jfets.lib` | An N-channel and a P-channel small-signal JFET. | `JN`, `JP` | — | Generic values. No single datasheet. Values are UNVERIFIED. |
| `models/jfet-2n5458.lib` | The 2N5458 N-channel JFET, mid-range values. | `J2N5458` | — | 2N5457/2N5458/2N5459 datasheet, onsemi. Values are UNVERIFIED. |
| `models/jfets-small.lib` | Two N-channel JFETs, the J201 (mid-range values) and the 2N5457 (typical values). | `J201`, `J2N5457` | — | J/SST201 series datasheet, Vishay Siliconix (document 70233); 2N5457/2N5458/2N5459 datasheet, onsemi. |
| `models/mosfet-bs170.lib` | The BS170 N-channel MOSFET. Level 1. | `MBS170` | `d g s b` | BS170 datasheet, onsemi. |
| `models/mosfets.lib` | An N-channel and a P-channel small-signal MOSFET, the 2N7000 and the BS250P. Level 1. | `M2N7000`, `MBS250` | `d g s b` | 2N7000 datasheet, Vishay Siliconix (document 70226); BS250P datasheet, Diodes Incorporated (DS33014). The BS250P `VTO` is UNVERIFIED (the sheet gives no typical threshold). |
| `models/led.lib` | Five 5 mm LED colors. | `LED_RED`, `LED_YELLOW`, `LED_GREEN`, `LED_BLUE`, `LED_WHITE` | — | Generic values. No single datasheet. Values are UNVERIFIED. Nearest published family: Kingbright 5 mm LEDs. |
| `models/opamp-jrc4558.cir` | A dual operational amplifier. | `JRC4558` | `inp inn out vcc vee` | NJM4558 datasheet, Nisshinbo Micro Devices (JRC). |
| `models/opamp-lm308.cir` | A single operational amplifier. | `LM308` | `inp inn out vcc vee` | LM108/LM208/LM308 datasheet, National Semiconductor. |
| `models/opamp-tl072.cir` | A dual JFET-input operational amplifier. | `TL072` | `inp inn out vcc vee` | TL07xx datasheet, Texas Instruments. |
| `models/opamp-lm741.cir` | A single operational amplifier. | `LM741` | `inp inn out vcc vee` | LM741 datasheet, Texas Instruments. The bandwidth is derived from the rise time. |
| `models/opamp-ne5532.cir` | A dual low-noise operational amplifier. | `NE5532` | `inp inn out vcc vee` | NE5532 datasheets, onsemi and Texas Instruments. |
| `models/opamp-opa2134.cir` | A dual JFET-input operational amplifier. | `OPA2134` | `inp inn out vcc vee` | OPA134/OPA2134/OPA4134 datasheet, Texas Instruments. |
| `models/ota-lm13700.cir` | One amplifier of a dual transconductance amplifier, without the buffer. | `LM13700` | `inp inn out iabc vcc vee` | LM13700 datasheet, Texas Instruments. |
| `models/transformer.cir` | An ideal two-winding transformer. | `transformer` | `p1 p2 s1 s2` | No manufacturer part. |
| `models/triode-12ax7.cir` | One section of a 12AX7 twin triode. | `T12AX7` | `a g k` | 12AX7 datasheet ET-T509B, General Electric. The grid current is UNVERIFIED. |
| `models/vactrol.cir` | A vactrol. It is an LED and a photoresistor in one package. | `vactrol` | `a k p1 p2` | Generic. No single datasheet. Values are UNVERIFIED. Nearest published families: Silonex and PerkinElmer vactrols. |

### Subcircuit pins

The op-amp subcircuits use the pins `inp inn out vcc vee`: the non-inverting input, the inverting input, the
output, the positive supply rail and the negative supply rail.

The LM13700 uses `inp inn out iabc vcc vee`. The current into `iabc` sets the gain. Set it with a resistor. The
editor draws this part as a box with the pin names. It has no row in the parts table.

The transformer uses `p1 p2` for the primary winding and `s1 s2` for the secondary winding.
The triode uses `a g k` for the plate, the grid and the cathode. The heater has no pins.
The Darlington uses `c b e` for the collector, the base and the emitter. Call it with an `X` line.
The vactrol uses `a k` for the LED anode and cathode, and `p1 p2` for the photoresistor terminals.

The transformer and the vactrol also take parameters:

- `transformer`: `n` (the turns ratio Ns/Np), `lp` (the primary inductance), `k` (the coupling).
- `vactrol`: `tau` (the lag time constant), `rdark` (the dark resistance), `gain` (the conductance per mA of
  LED current).

The defaults are in the `.subckt` line.

## Get the models

The package has no models. The models and the sample audio are in the repository.
Download one model into the same folder as your netlist:

```sh
curl -fsSLO https://raw.githubusercontent.com/4esv/ssp/main/models/opamp-tl072.cir
```

## Use a model

Write `.include <path>` in your netlist. A relative path is relative to the directory of the netlist file,
not to the directory where you run `ssp run`. Quotes around the path are optional. An absolute path also works.

```spice
* ssp:title TL072 unity-gain buffer
* ssp:input in
* ssp:output out
.include models/opamp-tl072.cir
V1 in 0 DC 1 AC 1
Vcc vcc 0 DC 15
Vee vee 0 DC -15
X1 in out out vcc vee TL072
Rl out 0 10k
.END
```

Save the netlist as `buffer.cir` in the repository root, then run it from any directory:

```sh
ssp run <repository>/buffer.cir
```

The `.include` line loads `models/opamp-tl072.cir`. The `X1` line calls the `TL072` subcircuit with the pins
`inp inn out vcc vee`. The output follows the input (unity gain).

### MOSFET pins

An `M` line has four nodes: drain, gate, source, bulk. Tie the bulk to the source. Give no `W` or `L`: the models
in `models/mosfets.lib` are fit at the default W = L.

```spice
.include models/mosfets.lib
M1 d g 0 0 M2N7000
M2 d2 g2 vcc vcc MBS250
```

## Parts table

`models/parts.toml` holds the parts table. Each row has these fields: `id`, `kind`, `model`, `symbol`,
`footprint`, `buy_url`, `provenance`.

| id | kind | model | footprint |
| --- | --- | --- | --- |
| `1N4148` | diode | `1N4148` | DO-35 |
| `1N914` | diode | `1N4148` | DO-35 |
| `2N5458` | njf | `J2N5458` | TO-92 |
| `2N3904` | npn | `Q2N3904` | TO-92 |
| `2N5088` | npn | `Q2N5088` | TO-92 |
| `MPSA18` | npn | `QMPSA18` | TO-92 |
| `BC549C` | npn | `QBC549C` | TO-92 |
| `MPSA13` | npn | `MPSA13` | TO-92 |
| `2N3906` | pnp | `Q2N3906` | TO-92 |
| `2N404` | pnp | `Q2N404` | TO-5 |
| `TL072` | opamp | `TL072` | DIP-8 |
| `NE5532` | opamp | `NE5532` | DIP-8 |
| `OPA2134` | opamp | `OPA2134` | DIP-8 |
| `LM741` | opamp | `LM741` | DIP-8 |
| `JRC4558` | opamp | `JRC4558` | DIP-8 |
| `LM308` | opamp | `LM308` | DIP-8 |
| `LED-RED` | led | `LED_RED` | LED-5MM |
| `LED-YELLOW` | led | `LED_YELLOW` | LED-5MM |
| `LED-GREEN` | led | `LED_GREEN` | LED-5MM |
| `LED-BLUE` | led | `LED_BLUE` | LED-5MM |
| `LED-WHITE` | led | `LED_WHITE` | LED-5MM |
| `TRANSFORMER` | transformer | `transformer` | none |
| `VACTROL` | vactrol | `vactrol` | none |
| `12AX7` | triode | `T12AX7` | NOVAL-9 |
| `ZENER-5V1` | zener | `DZ_5V1` | DO-35 |
| `ZENER-9V1` | zener | `DZ_9V1` | DO-35 |
| `BAT41` | schottky | `BAT41` | DO-35 |
| `1N34A` | diode | `1N34A` | DO-7 |
| `SCHOTTKY` | schottky | `DSCHOTTKY` | DO-35 |
| `JFET-N` | njf | `JN` | TO-92 |
| `JFET-P` | pjf | `JP` | TO-92 |
| `J201` | njf | `J201` | TO-92 |
| `2N5457` | njf | `J2N5457` | TO-92 |
| `BS170` | nmos | `MBS170` | TO-92 |
| `2N7000` | nmos | `M2N7000` | TO-92 |
| `BS250P` | pmos | `MBS250` | TO-92 (UNVERIFIED) |

### The `ssp:part` directive

Write `* ssp:part <ref> <id>` to map a netlist reference to a part id. The directive sets the symbol, the
footprint and the buy link for that reference.

```spice
* ssp:part D1 1N4148
V1 a 0 5
D1 a b DGEN
R1 b 0 1k
.MODEL DGEN D
.END
```

Here `D1` uses the `1N4148` part row and the `DGEN` model. The part row gives the footprint and the buy link.
The model gives the simulation. The schematic uses the symbol of the part id.

A `<ref>` that is not in the netlist gives a warning. An `<id>` that is not in `models/parts.toml` gives an
error. The editor and `ssp run` both report these problems.
Without the directive, the loader matches the part by kind and model name.

## Editor palette

The editor palette offers kinds, not part ids: resistor, capacitor, electrolytic, inductor, diode, zener,
schottky, led, npn, pnp, njf, pjf, nmos, pmos, opamp5, transformer, triode, pot, switch-1, switch-2, switch-3, battery, source, jack-in, jack-out.

A semiconductor kind places a default model. These ids match a palette kind's default model:

| Palette kind | Default model | Part id |
| --- | --- | --- |
| zener | `DZ_5V1` | `ZENER-5V1` |
| schottky | `DSCHOTTKY` | `SCHOTTKY` |
| led | `LED_RED` | `LED-RED` |
| njf | `JN` | `JFET-N` |
| pjf | `JP` | `JFET-P` |
| nmos | `M2N7000` | `2N7000` |
| pmos | `MBS250` | `BS250P` |
| triode | `T12AX7` | `12AX7` |

The transformer kind places the `transformer` subcircuit with a turns ratio of 1.

The other ids in the parts table are not on the palette. The diode kind places a generic `DGEN` model and the npn kind
a generic `QNPN` model. Neither has a part id.

`SchematicEdits.GroupOf` gives the palette group of a kind. A kind with no group shows in Other.

## Supply your own model

The `1N4148` and `1N914` parts use the `1N4148` model in `models/diodes-si.lib`. Other pedal parts, for
example `BC109`, are not bundled.

Write the model in your netlist, or add a `.lib` file and `.include` it. Write the values from the datasheet
(clean-room rule). Change the name and the values for your part. Do not copy model text from a manufacturer
file or from another simulation tool.

```spice
.model QNPN NPN (IS=1e-14 BF=200)
Q1 c b 0 QNPN
```

To ship a model in this repository, add the provenance header to the file.

## Cabinet impulse response

`models/ir/cab-1x12.wav` is a synthetic cabinet impulse response. It is not a measurement of a real cabinet.
See `models/ir/README.md` for the format and the license. Use it with `ssp render`:

```sh
ssp render file.cir --in a.wav --out b.wav --ir models/ir/cab-1x12.wav
```
