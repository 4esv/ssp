# Web app

The web app is at <https://ssp.aesv.io>. It is a static page. It runs the simulation in your browser and
sends no circuit to a server. These documents are at <https://ssp.aesv.io/docs/>.
Each document has a Markdown copy and a plain text copy. The links are at the foot of the page.
The home page shows what the app does and plays one guitar part through four circuits. The bar at the top links to
the Editor, the Gallery and the Docs from each page. The Gallery lists the circuits of the library, with one line
about each. A link opens that circuit by its name, for example <https://ssp.aesv.io/editor#clean-boost>.

## Draw your first pedal

These steps draw a fuzz with one transistor. You need no parts and no account.
"Tap" is a click or a touch. The names in the steps, such as `Q1`, are the names that the editor gives the parts.

1. Open the [editor](https://ssp.aesv.io/editor) and press New. The canvas is empty.
2. Tap Transistors in the palette, then Npn. This is the transistor, `Q1`. It has the collector pin at the top,
   the base pin at the left and the emitter pin at the bottom.
3. Tap the base pin of `Q1`. Tap the "+" at its left and pick Capacitor. `C1` lets the guitar signal in.
4. The free pin of `C1` is now active. Tap the "+" at its left and pick Source. `V1` stands for the guitar.
5. The free pin of `V1` is now active. Tap a "+" and pick Ground.
6. Tap the emitter pin of `Q1`, tap the "+" below it and pick Ground.
7. Tap the collector pin of `Q1`, tap the "+" above it and pick Resistor. Then tap the "+" above `R1` and pick
   Battery. `V2` is 9 V.
8. The free pin of `V2` is now active. Tap a "+" and pick Ground.
9. Tap the collector pin of `Q1` again. Tap the "+" at its right and pick Capacitor. Then tap the "+" at the right
   of `C2` and pick Pot. `RV1` is the volume knob.
10. The free pin of `RV1` is now active. Tap the "+" below it and pick Ground.
11. Tap the middle pin of `RV1`, tap its "+" and pick Jack out.
12. Tap the pin of `V1` beside `C1`, tap a "+" and pick Jack in.
13. The transistor needs a resistor that turns it on. Tap the pin of `C1` beside `Q1`, tap the "+" above it and pick
    Resistor. Then tap the "+" above `R2`, pick Connect to a pin, and tap the collector pin of `Q1`.
14. Tap `R2`. Type `470k` in the box and press Enter.
15. Press Run and open the Results panel. It shows no error, and the collector of `Q1` is at 2.23 V. The clip
    then plays.
16. The pedal is loud. In the Knobs panel, move `RV1` to 20%. In the Listen panel, press Play.

If a step goes wrong, press Undo. The Netlist panel shows the same pedal as text:

```spice
* schematic
* ssp:input n5
* ssp:output n7
.model QNPN NPN (IS=1e-14 BF=200)
Q1 n8 n2 0 0 QNPN
C1 n2 n5 100n
V1 n5 0 DC 0 AC 1 SINE(0 1 1k)
R1 n8 n4 10k
V2 n4 0 DC 9
C2 n8 n6 100n
RV1_1 n6 n7 5k
RV1_2 n7 0 5k
* ssp:knob RV1 linear 0.2
R2 n2 n8 470k
.end
```

Now change it. Set `C1` to `1u` for more bass, or `C2` to `10n` for less. Export .cir in the Projects list
saves the text as a file, and [`ssp run`](cli.md#ssp-run) reads the same file.

## The editor

The editor opens with the schematic at the left and five panels at the right. Press Panels at the top to open one
of the others.

| Panel | On a phone | Open at first | What it does |
|---|---|---|---|
| Schematic | | Yes | Draws the circuit and edits it. |
| Listen | Listen | Yes | [Plays a sample](#listen) through the circuit. |
| Knobs | Knobs | Yes | [Turns the pots](#plots-compare-and-knobs) and sets the switches. |
| Netlist | Netlist | Yes | The circuit as text. |
| Plots | Plots | Yes | [Frequency response](#plots-compare-and-knobs), impedance and noise. |
| Results | Results | Yes | [Errors, warnings and voltages](#run-and-results). |
| Virtual amp | Amp | No | [Plays the circuit](#virtual-amp) in front of an amp. |
| Monitor | Monitor | No | [Plays your audio input](#listen) through the circuit. |
| Compare | Compare | No | [Plots the gain](#plots-compare-and-knobs) for some values of one part. |
| Calculators | Calculators | No | [Works out a value](#calculators) and writes it to the circuit. |
| DC overlay | DC | No | The DC voltage of each node, as a list. |

On a narrow screen the schematic fills the screen, and the panel bar at the bottom opens one other panel over it.
The netlist is the source of truth. The schematic is a drawing of it. A change in the schematic changes the
netlist, and a change in the netlist redraws the schematic. The name of the project and the Projects list
are at the top.

### Arrange the panels

On a wide screen each panel beside the schematic has a tab. Drag a tab to move its panel. Outlines show the places where you can
drop it: an edge of a group, or the middle of a group for a tab beside its panels.
You can also press ▾ beside the tab that shows. Its menu has these choices:

| Choice | What it does |
|---|---|
| Left, Right, Top, Bottom | Puts the panel at that edge of the layout. |
| Tab Beside Schematic, Tab Beside Results, and so on | Makes the panel a tab beside that panel. |
| In a Window | Puts the panel in a window over the layout. |
| Hide | Hides the panel. |

Press × beside a tab to hide its panel. Press Panels, then its name, to show it again.
Reset layout, in the same menu, puts each panel back.
Press Help in the toolbar to see the first steps, these steps for the panels, and the keys.

On a phone there are no groups and no edges. Tap a name in the panel bar to open that panel. Tap it again to
hide the panel. More shows the names of the other panels.

With the focus on a tab, Alt+Shift+Arrow puts its panel at that edge, and Alt+Shift+M moves it to the next group.
Drag the border between two groups to change their sizes. Dock on a window makes its panel a tab again.

### Add a part

1. Tap a group in the palette, such as Passive or ICs. The palette shows the parts of the group. Or type a
   name or a key from the table below in the Find box, such as `op-amp` or `z`. Tap a group to go back.
2. Tap a part in the palette. The part appears near the centre of the canvas. Enter in the Find box adds the
   first part.
3. Tap a pin of a part on the canvas. Small "+" marks show the free directions around the pin. Tap a "+".
   A menu lists the parts, Wire, Ground and Connect to a pin. The part you pick joins that pin.

With a pin active, press an arrow key to choose a direction, then a letter:

| Key | Part | Key | Part |
|---|---|---|---|
| `r` | Resistor | `m` | N-MOSFET |
| `c` | Capacitor | `u` | P-MOSFET |
| `e` | Electrolytic | `a` | Op-amp |
| `h` | Inductor | `t` | Triode |
| `x` | Transformer | `p` | Pot |
| `d` | Diode | `b` | Battery |
| `z` | Zener | `s` | Source |
| `k` | Schottky | `i` | Jack in |
| `l` | LED | `o` | Jack out |
| `q` | NPN | `w` | Wire |
| `n` | PNP | `g` | Ground |
| `j` | NJF (N-channel JFET) | `y` | PJF (P-channel JFET) |

`g` needs no direction. Tab makes the next pin active, and Shift+Tab the pin before it.

A transformer has a turns ratio of 1. To change it, tap the transformer, type a new ratio in the box and press Enter.
The ratio is the secondary turns divided by the primary turns. It is `n` on the `X` line of the transformer.

The palette opens at the group you used last. The groups are Passive, Diodes, Transistors, ICs, Tubes, Controls,
and Sources and jacks. The switches are in Controls. Blocks is at the end of each group. A block is a ready-made stage
(a gain stage, a clipper, a tone control) or one of your saved blocks. Pick a block, then tap an empty spot, a
wire or a junction to insert it.

### Wire two pins

Tap the first pin, tap a "+", pick Connect to a pin in the menu, and tap the second pin.
To draw a wire step by step, pick Wire in the menu. The wire grows by one step, and its end shows new "+" marks.
Ground in the menu ties a pin to ground (node 0). To ground more than one pin, choose the Ground tool, then tap each
pin. A circuit needs one node tied to ground.

### Jack in and Jack out

A Jack in marks the input of the circuit, a Jack out the output. They write the `* ssp:input` and
`* ssp:output` lines of the netlist. Tap a pin first, then tap Jack in or Jack out in the palette, or pick it
in the menu of the pin. With no pin active, Jack in adds a source with its return on ground. Its free pin is
the signal. Listen, Monitor and the Virtual amp need a Jack in. The Virtual amp also needs a Jack out.
The marker is at a pin of the node, where it covers no part, label or wire. If the pin has no room, a lead joins them.

### Select, move and edit

- Tap a part to select it. Its value shows in a box. Type a new value and press Enter, or tap anywhere else.
  Press Escape to keep the old value. The value uses the same syntax as `--set` in the
  [CLI](cli.md#number-syntax). The box also reads `4,7k`, `470R` and `4R7`.
- Drag a part to move it. A long press opens Delete, Rotate, Flip and Duplicate.
- With a part selected, press `r` to rotate, `h` or `v` to flip, an arrow key to move, and Delete to remove it.
- The buttons Delete, Rotate, Flip and Duplicate also show when you tap a part. Only a resistor, a capacitor, an
  inductor and a transformer have a value box. The up and down arrow keys in it go to the next E12 value. For any
  other part, change its line in the Netlist panel.
- Choose Select and drag a box to select a group. Shift and a drag do the same. The group actions are Delete, Copy,
  Cut and Save as block. After a copy, the toolbar has Paste.
- Drag a knob on the canvas to turn a pot. A double-click sets it to 50%. Tap the lever of a switch to change it.
- Drag the empty canvas to move the view. The wheel and two fingers zoom.
- Tap a wire to select it. A box shows the name of its net. Type a new name and press Enter.
- Zoom with the `-` and `+` buttons or keys. Press `0` to fit the circuit. Undo and Redo are in the toolbar.
- New starts an empty sheet as a new project. The old circuit stays in Projects.

These keys work when the canvas has the focus. A tap on the canvas gives it the focus.

| Key | Selection | What it does |
|---|---|---|
| `r` | One part | Turns the part. |
| `h` or `f` | One part | Flips the part left to right. |
| `v` | One part | Flips the part top to bottom. |
| `d` | One part | Adds a copy of the part. |
| Arrow keys | One part | Moves the part by one grid step. |
| Delete, Backspace or `x` | Parts or a wire | Removes the selection. |
| Ctrl+C, Ctrl+X, Ctrl+V | Parts | Copies, cuts and pastes. On a Mac, use Cmd. |
| Ctrl+A | Not needed | Selects each part. On a Mac, use Cmd. |
| `f` | A group | Fits the view to the group. |
| `-`, `+` and `0` | Not needed | Zooms out, zooms in and fits the circuit. |
| Escape | Not needed | Clears the selection. |

The problems list on the canvas names each problem. Tap a problem to select its part.
While the netlist has an error, the palette and the edit tools are off. Fix the error in the Netlist panel.

### Run and results

Press Run (Ctrl+Enter or Cmd+Enter). The Results panel shows the diagnostics and the DC voltage of each node,
and the schematic shows the voltage on each net. "Show internal nodes" adds the nodes inside an op-amp or a tube.
An edit solves the circuit again by itself, a short time
after the last change. The toolbar shows "Solving…" during the solve and "Stale" when the last edit does not
solve. The results then stay from the last good run. Before the first good run it shows "Not ready", and the line
above the canvas says what the circuit still needs.

The run is the same small-signal analysis as `ssp run`. It does not show clipping. Use Listen to hear it.

### Plots, compare and knobs

Plots shows the frequency response (magnitude in dB and phase), the impedance and the noise density. The frequency
response has a curve for the output and one for the input. "Show every node" adds the others. The axes
are logarithmic in frequency. The impedance and the noise need an output node, and the noise also needs a Jack in.

Compare plots the gain for a list of values of one resistor, capacitor or inductor. Pick a part, type values such
as `1k, 4k7, 10k`, and press Compare. Freeze keeps a result on the plot while you change the circuit. Clear frozen
takes it off.
Knobs shows a slider for each `* ssp:knob` line and a button group for each switch. The circuit runs again after
each change.

### Calculators

Pick a calculator and type its inputs. The values are in base units: ohms, farads, volts and amperes.

| Calculator | Result |
|---|---|
| RC filter | The cutoff frequency of a resistor and a capacitor. |
| Divider | The output voltage of two resistors. |
| Non-inverting gain | The gain of an op-amp stage with two resistors. |
| LED resistor | The series resistor for an LED. |

To use the values, pick New part or a part of the circuit for each one, then press Write to schematic.

### Listen

The Listen panel renders a sample through the circuit and plays it. It is a transient analysis, like
`ssp render`, so a clipper clips.

1. Pick a sample, or choose "Load a WAV file...". The limit is 10 s and 20 MB. For a longer file, the panel offers
   its first 10 s.
2. Press Play. Run also starts a clip when the run has no errors.
3. Press Render again to render again, Cancel to stop a render, and Download WAV to save the result.

The clip plays through a cabinet impulse response. The text below the buttons gives the peak of the output in dBFS.
Above 0 dBFS the browser clips the sound, so turn the volume of the circuit down.
A render takes seconds. Change the circuit and the panel says "Out of date". Play old plays the old render.
The Monitor panel plays the input of your audio device through the circuit. Press Start monitor,
and use headphones. It is not real time, and the panel shows the latency.

### Virtual amp

The Virtual amp panel plays a sample through a chain of blocks: a gain stage, a tone stack and a power section.
Pick a block for each stage, set the knobs, and press Try to hear the chain.
"Use my circuit as the pedal" puts the circuit of the editor first in the chain. It needs a Jack in and a
Jack out.

### Share links and exports

Export in the toolbar opens the Export menu. Share link in it copies a link that holds the netlist. The text of the
netlist is in the part of the address after `#`, so no server stores it. Open the link and the editor loads that
circuit as a new project.
The Export menu also has these items:

| Item | Result |
|---|---|
| Download SVG | The schematic as an SVG file. |
| Download PDF | The schematic and the parts list as a PDF file. |
| Parts CSV | The parts list as a CSV file. |
| Parts | The parts list on screen, with a search link for each part. |

The editor saves each project in your browser, a short time after each edit. The Projects list opens, duplicates
and deletes projects. New in the list starts a new project with a starter circuit.
Export .cir saves the netlist as a file. Import .cir loads a netlist file of up to 1 MB.

### Shortcuts

These keys work in the whole editor. On a Mac, use Cmd in place of Ctrl.

| Action | Keys |
|---|---|
| Run | Ctrl+Enter |
| Undo | Ctrl+Z |
| Redo | Ctrl+Shift+Z |
| Copy the share link | Ctrl+Shift+L |
| Download SVG | Ctrl+Shift+E |
| Open the command palette, a search box for these actions | Ctrl+K |
| Show the first steps and the keys | ? |
