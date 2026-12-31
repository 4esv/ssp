# File format

A circuit has two files:

| File | Contents | Required |
|---|---|---|
| `<name>.cir` | A SPICE netlist. This file is the source of truth. | Yes |
| `<name>.layout.toml` | Schematic positions for the parts in the netlist. A circuit in `circuits/library/` or `circuits/blocks/` can have one. The gallery and the editor then draw the circuit from it. | No |

## Directives

ssp reads directives from comment lines in the netlist. Other SPICE tools ignore these lines.

| Directive | Meaning |
|---|---|
| `* ssp:title <text>` | The title of the circuit. |
| `* ssp:input <node>` | The node that receives the input signal. `ssp render` and the noise need it. |
| `* ssp:output <node>` | The node that gives the output signal. Without this line, the output is the node `out`. A node that is not in the netlist gives an error diagnostic. |
| `* ssp:knob <part> <taper> <pos>` | A potentiometer, its taper, and its position. The netlist holds two resistors, `<part>_1` (top to wiper) and `<part>_2` (wiper to bottom). ssp keeps their sum and sets `<part>_2` to the share of the total that the taper gives. A missing resistor, an unknown taper, or a position outside 0 to 1 gives an error diagnostic. |
| `* ssp:switch <part> <pos>` | A switch and its position. The netlist holds one resistor for each throw: `<part>_1` to `<part>_n`, at most 3. The resistor of the chosen throw is 1 mohm (closed). The others are 1 Gohm (open). Position 0 opens all throws. A switch with one throw is on at 1 and off at 0. A missing `<part>_1` resistor or a position outside 0 to n gives an error diagnostic. |
| `* ssp:part <ref> <part-id>` | The part in the parts table (`models/parts.toml`) that a reference uses. This mapping wins over the default mapping by kind and model name. An unknown part id gives an error diagnostic. A reference that is not in the netlist gives a warning. |

Rules:

- A directive line starts with `* ssp:` at the start of the line. Leading white space is allowed. The space after
  `*` is optional, and the case does not matter.
- `<pos>` is a number. For `knob`, it is the fraction of the turn, from 0 (0%) to 1 (100%). For `switch`, it is
  a whole number, the throw that is closed.
- The name `<part>` of a knob or a switch starts with `R`, for example `RV1`, because its parts are resistors.
- `<taper>` of a `knob` is `linear`, `log` or `revlog`. At the half-way position, the share below the wiper is
  50% for `linear`, 10% for `log` and 90% for `revlog`.
- An unknown directive, or a directive with the wrong arguments, gives a diagnostic with severity warning.
  The line is ignored.
- If a directive is given more than once, the last `title`, `input` or `output` is used. Every `knob`, `switch`
  and `part` is kept.
- A relative `.include` path resolves against the directory of the netlist file. The path may be quoted or not.

## Example

```spice
* ssp:title RC low-pass
* ssp:input in
* ssp:output out
V1 in 0 AC 1
R1 in out 10k
C1 out 0 10n
.end
```

## Lines

- Line 1 is the title, as in other SPICE tools. ssp does not read a part on line 1, and gives a warning. A line
  that starts with `*` can be line 1.
- `.end` is optional. Only comments can follow it.
- Text after `;` or `$` is a comment.

## Netlists from other programs

ssp reads a SPICE netlist that LTspice or KiCad writes. These lines and settings do not stop it:

| Text | Result |
|---|---|
| `.backanno`, `.save`, `.probe`, `.options plotwinsize=0`, a `.control` block | Not read. They do not change the circuit. |
| `.lib` with a standard LTspice file, for example `standard.bjt` | Not read, with an info message. Add a `.model` line for each model that a part uses. |
| `Vceo=40`, `mfg=...`, `tol=5` and other ratings | Not read. |
| `Rser=0.1` on a part | Not used, with a warning. |
| A `.model` setting that ssp does not have | Not used, with a warning that names it. |
| `/out` and `Net-(C1-Pad1)` | Node names. Write a directive with the same name, for example `* ssp:output /out`. |

## Nodes

- `0` is ground. `gnd` is the same node, in upper case or lower case. A subcircuit that declares a pin with the
  name `gnd` uses its own pin.
- A node name has no case: `in` and `IN` are one node. ssp shows the first spelling in the netlist.

## Values

The value of a part is a number, an optional scale suffix and an optional unit, for example `10k`, `100nF` or
`4k7`. [cli.md](cli.md) has the suffixes and the units. Do not put a space before the suffix.

| Text | ssp reads | Diagnostic |
|---|---|---|
| `1M` | 0.001. In SPICE, `M` and `m` are milli. | A warning for a resistor or a capacitor. Write `1meg` for 1 megohm. |
| `1F` | 1e-15. In SPICE, `F` and `f` are femto. | A warning for a capacitor. Write `1u` for 1 microfarad. |
| `10x` | 1e7, as the SPICE reader does. | A warning that names the letters. |
| `4,7k` or `10 k` | Nothing. | An error that gives the text to write. |

## Expressions

A behavioral source (`B`) takes its value from an expression, for example `B1 out 0 V={tanh(2*V(in))}`.
The expression can use these operators and functions:

| Group | Operators and functions |
|---|---|
| Operators | `+`, `-`, `*`, `/`, `%`, `**` and `^` (power), comparisons, `x ? y : z` |
| Powers and logarithms | `sqrt`, `square`, `cbrt`, `pow`, `pwr`, `pwrs`, `hypot`, `exp`, `ln` and `log` (base e), `log10` |
| Trigonometry | `sin`, `cos`, `tan`, `asin`, `acos`, `atan`, `atan2`, `sinh`, `cosh`, `tanh`, `asinh`, `acosh`, `atanh` |
| Size and sign | `abs`, `fabs`, `sgn`, `min`, `max`, `limit`, `uplim`, `dnlim` |
| Steps | `u`, `uramp`, `floor`, `ceil`, `round`, `int`, `buf`, `inv` |
| Selection | `if(x,y,z)`, `table(x,x1,y1,x2,y2,...)` |

Rules:

- `acosh(x)` is 0 for x below 1. `int(x)` removes the fraction, so `int(-1.7)` is -1.
- `buf(x)` is 1 for x above 0.5, and 0 for other values. `inv(x)` is the opposite.
- The value of a resistor or another part cannot use `asinh` or `acosh`.
- A `.func` line does not replace `cbrt`, `int`, `buf` or `inv` in a behavioral source. Use a different name.
- `sign` and `pos` are not functions of ssp. Write `sgn(x)` for the sign and `uramp(x)` for the positive part.

## Compatibility

The file format follows [Semantic Versioning](https://semver.org/spec/v2.0.0.html) from version 1.0.0.
A breaking change raises the major version of the tool. A corrected simulation value is a fix, not a break,
and the release notes name it.

| File | A breaking change | An additive change |
|---|---|---|
| Netlist (`.cir`) | A valid netlist now gives an error. ssp drops an element or reads a value differently. | A new directive, a new part or a new model. |
| Layout (`.layout.toml`) | A valid layout now gives an error. A position moves without a reason. | A new key with a default. |

## Layout file

It is TOML. It holds the schematic position of each reference and the points of each wire.

```toml
[[part]]
ref = "R1"
x = 40.0
y = -20.0
rotation = 90
flip = false

[[wire]]
net = "out"
points = [[40.0, 0.0], [80.0, 0.0]]
```

| Table | Key | Meaning |
|---|---|---|
| `part` | `ref` | A reference in the netlist. Required. |
| `part` | `x`, `y` | The position. Numbers. Required. |
| `part` | `rotation` | Degrees. A multiple of 90. Default 0. |
| `part` | `flip` | `true` or `false`. Default `false`. |
| `wire` | `net` | The net that the wire belongs to. Required. |
| `wire` | `points` | A list of `[x, y]` points. At least two. Required. |

Rules:

- A file that is not valid TOML, or that has a missing or wrongly typed key, is an error.
  `Layout.Read` throws `InvalidDataException`.
- `Layout.Validate` checks the layout against the netlist. Each of these gives a diagnostic with severity
  error: a reference that is not in the netlist, a reference that is placed more than once, a rotation that is
  not a multiple of 90, a net that is not in the netlist, a wire with fewer than two points.
- References and nets match without regard to case. A reference with no `part` entry is allowed.
- `Layout.Write` gives the same text for the same layout.

## LTspice import

`AscImporter.ToNetlist` makes a netlist from the text of an LTspice `.asc` file.
`AscImporter.Import` gives the same netlist and the diagnostics.

| `.asc` line | Result |
|---|---|
| `WIRE x1 y1 x2 y2` | Connects the two points. |
| `FLAG x y <name>` | Gives the name to the net at the point. `0` is ground. |
| `SYMBOL <name> x y <orientation>` | One element. The pins come from `PinTable.Builtin`. |
| `SYMATTR InstName <ref>` | The reference of the element. |
| `SYMATTR Value <value>` | The value or model name of the element. |
| `TEXT x y <align> <size> !<directive>` | A SPICE line, for example `.model`. |

Rules:

- The symbols are `res`, `cap`, `ind`, `diode`, `npn`, `pnp`, `njf` and `opamp`. Any other symbol gives a
  diagnostic with severity error that names the symbol. The symbol is not imported.
- The orientation is `R0`, `R90`, `R180`, `R270`, `M0`, `M90`, `M180` or `M270`. Any other orientation gives a
  diagnostic with severity error. A symbol with no `InstName` also gives one.
- A wire end, a pin or a flag on a wire connects to that wire, also between the ends of the wire.
- Flags with the same name are one net. A net with no flag gets the name `N001`, `N002` and so on, in the
  order of the pins. Other lines, such as `WINDOW`, `SHEET` and `TEXT` comments, are ignored.
- The netlist has the elements in file order, then the directives, then `.end`.

### Layout import

`AscImporter.ToLayout` makes a layout from the text of an LTspice `.asc` file. Write it with `Layout.Write`
to get the layout file.

- Each symbol that the netlist import includes gets one `part` entry with the same reference. Other symbols
  get no entry. The layout has no wires.
- `x` and `y` are in LTspice units. They are the LTspice position of the ssp symbol origin: the first pin for
  `res`, `cap`, `ind`, `diode`, `npn`, `pnp` and `njf`, and the point between the two inputs for `opamp`.
- LTspice turns clockwise and the layout turns counter-clockwise. An `M` orientation sets `flip = true`.
- The LTspice `res`, `cap`, `ind` and `diode` symbols are vertical at `R0`, and the ssp symbols are horizontal
  at rotation 0. Thus these symbols get 270 degrees more rotation:

| Orientation | `res`, `cap`, `ind`, `diode` | `npn`, `pnp`, `njf`, `opamp` |
|---|---|---|
| `R0` | 270 | 0 |
| `R90` | 180 | 270 |
| `R180` | 90 | 180 |
| `R270` | 0 | 90 |
| `M0` | 270, flip | 180, flip |
| `M90` | 180, flip | 90, flip |
| `M180` | 90, flip | 0, flip |
| `M270` | 0, flip | 270, flip |
