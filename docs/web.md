# Web app

The web app is at <https://ssp.aesv.io>. It is a static page. It runs the simulation in your browser and
sends no circuit to a server. These documents are at <https://ssp.aesv.io/docs/>.
Each document has a Markdown copy and a plain text copy. The links are at the foot of the page.
The home page shows what the app does and plays one guitar part through four circuits. The bar at the top links to
the Editor, the Gallery and the Docs from each page. The Gallery lists the circuits of the library, with one line
about each. A link opens that circuit by its name, for example <https://ssp.aesv.io/editor#clean-boost>.

## Compare the waveforms on the home page

Press a sound to play it. Press it again to pause or resume. Select Loop to repeat the clip.

Steady note shows how the circuit changes a single tone.
Select Guitar clip to see the recording that you hear.
The dashed line shows the dry guitar. The solid line shows the signal through the pedal and the cabinet.
The recordings use different playback gains. The traces show the playback levels.

Drag the playhead on the lower strip, or use the arrow keys to move it by one millisecond.
The upper trace starts at the playhead and spans ten divisions.
Select the time per division to see more or less of the recording.
With reduced motion, pause or move the playhead to update the upper trace.

## The editor

The editor opens with the schematic at the left, and Listen, Knobs, Netlist, Plots and Results at the right.
Press Panels at the top to open one of the others: Virtual amp, Monitor, Compare, Calculators and DC overlay.
On a narrow screen the schematic fills the screen, and the panel bar at the bottom opens one other panel over it.
The netlist is the source of truth. The schematic is a drawing of it. A change in the schematic changes the
netlist, and a change in the netlist redraws the schematic. The name of the project and the Projects list
are at the top.

### Arrange the panels

On a wide screen each panel beside the schematic has a tab. Drag a tab to move its panel. Outlines show the places where you can
drop it: an edge of a group, or the middle of a group for a tab beside its panels.
You can also press ▾ beside the tab that shows. The Dock menu has these choices:

| Choice | What it does |
|---|---|
| Left, Right, Top, Bottom | Puts the panel at that edge of the layout. |
| With Schematic, With Results, and so on | Makes the panel a tab beside that panel. |
| Float | Puts the panel in a window over the layout. |

Press × beside a tab to hide its panel. Press Panels, then its name, to show it again.
Reset layout, in the same menu, puts each panel back.

On a phone there are no groups and no edges. Tap a name in the panel bar to open that panel. Tap it again to
hide the panel. More shows the names of the other panels.

### Add a part

1. Tap a group in the palette, such as Passive or ICs. The palette shows the parts of the group. Or type a
   name or a key from the table below in the Find box, such as `op-amp` or `z`. Tap a group to go back.
2. Tap a part in the palette. The part appears at the centre of the canvas. Enter in the Find box adds the
   first part.
3. Tap a pin of a part on the canvas. Small "+" marks show the free directions around the pin. Tap a "+".
   A menu lists the parts, Wire, Ground and Connect to a pin. The part you pick joins that pin.

With a pin active, press an arrow key to choose a direction, then a letter:

| Key | Part | Key | Part | Key | Part |
|---|---|---|---|---|---|
| `r` | Resistor | `l` | LED | `p` | Pot |
| `c` | Capacitor | `q` | NPN | `b` | Battery |
| `e` | Electrolytic | `n` | PNP | `s` | Source |
| `h` | Inductor | `j` | N-channel JFET | `i` | Jack in |
| `d` | Diode | `y` | P-channel JFET | `o` | Jack out |
| `z` | Zener | `w` | Wire | `g` | Ground |
| `k` | Schottky | `m` | N-channel MOSFET | `u` | P-channel MOSFET |
| `a` | Op-amp | `x` | Transformer | | |

A transformer has a turns ratio of 1. To change it, tap the transformer, type a new ratio in the box and press Enter.
The ratio is the secondary turns divided by the primary turns. It is `n` on the `X` line of the transformer.

The palette opens at the group you used last. It also has switches and Blocks. A block is a ready-made stage
(a gain stage, a clipper, a tone control) or one of your saved blocks. Pick a block, then tap an empty spot, a
wire or a junction to insert it.

### Wire two pins

Tap the first pin, tap a "+", pick Connect to a pin in the menu, and tap the second pin.
Or choose the Wire tool, tap a pin, and pick a direction.
The Ground tool, or Ground in the menu, ties a pin to ground (node 0). A circuit needs one node tied to ground.

### Jack in and Jack out

A Jack in marks the input of the circuit, a Jack out the output. They write the `* ssp:input` and
`* ssp:output` lines of the netlist. Tap a pin first, then tap Jack in or Jack out in the palette, or pick it
in the menu of the pin. Listen, Monitor and the Virtual amp need a Jack in. The Virtual amp also needs a Jack out.
The marker is at a pin of the node, where it covers no part, label or wire. If the pin has no room, a lead joins them.

### Select, move and edit

- Tap a part to select it. Its value shows in a box. Type a new value and press Enter. The value uses the
  same syntax as `--set` in the [CLI](cli.md#number-syntax).
- Drag a part to move it. A long press opens Delete, Rotate, Flip and Duplicate.
- With a part selected, press `r` to rotate, `h` or `v` to flip, an arrow key to move, and Delete to remove it.
- Choose Select and drag a box to select a group. The group actions are Delete, Copy, Cut and Save as block.
- Tap a wire to select it. A box shows the name of its net. Type a new name and press Enter.
- Zoom with the `-` and `+` buttons or keys. Press `0` to fit the circuit. Undo and Redo are in the toolbar.

The problems list on the canvas names each problem. Tap a problem to select its part.
While the netlist has an error, the palette and the edit tools are off. Fix the error in the Netlist panel.

### Run and results

Press Run (Ctrl+Enter or Cmd+Enter). The Results panel shows the diagnostics and the DC voltage of each node,
and the schematic shows the voltage on each net. An edit solves the circuit again by itself, a short time
after the last change. The toolbar shows "Solving…" during the solve and "Stale" when the last edit does not
solve. The results then stay from the last good run.

The run is the same small-signal analysis as `ssp run`. It does not show clipping. Use Listen to hear it.

### Plots, compare and knobs

Plots shows the frequency response (magnitude in dB and phase), the impedance and the noise density. The frequency
response has a curve for the output and one for the input. "Show every node" adds the others. The axes
are logarithmic in frequency.

Compare plots the gain for a list of values of one part. Pick a part, type values such as `1k, 4k7, 10k`, and
press Compare. Freeze keeps a result on the plot while you change the circuit.
Knobs shows a slider for each `* ssp:knob` line and a button group for each switch.

### Listen

The Listen panel renders a sample through the circuit and plays it. It is a transient analysis, like
`ssp render`, so a clipper clips.

1. Pick a sample, or choose "Load a WAV file...".
2. Press Play. Run also starts a clip when the run has no errors.
3. Press Render again to render again, Cancel to stop a render, and Download WAV to save the result.

The clip plays through a cabinet impulse response when the sample rate fits it.
A render takes seconds. Change the circuit and the panel says "Out of date". Play old plays the old render.
The Monitor panel plays the input of your audio device through the circuit. Press Start monitor.
It is not real time, and the panel shows the latency.

### Virtual amp

The Virtual amp panel plays a sample through a chain of blocks, one for each stage of an amp.
Pick a block for each stage, set the knobs, and press Try to hear the chain.
"Use my circuit as the pedal" puts the circuit of the editor first in the chain. It needs a Jack in and a
Jack out.

### Share links and exports

Share link copies a link that holds the netlist. The text of the netlist is in the part of the address after
`#`, so no server stores it. Open the link and the editor loads that circuit as a new project.
The Export menu also has these items:

| Item | Result |
|---|---|
| Download SVG | The schematic as an SVG file. |
| Download PDF | The schematic and the parts list as a PDF file. |
| Parts CSV | The parts list as a CSV file. |
| Parts | The parts list on screen, with a search link for each part. |

The editor saves each project in your browser. The Projects list opens, duplicates and deletes projects.
Export .cir saves the netlist as a file. Import .cir loads a netlist file.

### Shortcuts

| Action | Keys |
|---|---|
| Run | Ctrl+Enter or Cmd+Enter |
| Undo, Redo | Ctrl+Z, Ctrl+Shift+Z |
| Share link, Download SVG | Ctrl+Shift+L, Ctrl+Shift+E |
| Command palette | Ctrl+K |
| Shortcut sheet | ? |
