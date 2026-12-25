# VAG M73 Cluster Tool

Reads, backs up and modifies Magneti Marelli **M73** instrument clusters, often called **Jaeger** or **MM73** clusters, through the OBD port. On the Audi A4 B5 one, it adds a needle sweep, instant needle lighting and a trip computer on the **half FIS** display, a feature normally reserved for full FIS clusters. No desoldering, no BDM.

![Screenshot](docs/screenshot.png)

- [Is my cluster supported?](#is-my-cluster-supported)
- [Quick start](#quick-start)
- [The buttons](#the-buttons)
- [The options](#the-options)
- [Erase and rewrite](#erase-and-rewrite)
- [If something goes wrong](#if-something-goes-wrong)
- [How it works](#how-it-works)

## Is my cluster supported?

The M73 was fitted to the Audi A4 B5, A3 8L, A6 C5 and TT 8N, and to the VW New Beetle. Sellers and repair shops often list it as *Jaeger*, a brand of the Magneti Marelli group. The part number is not enough to tell, since some were also made by VDO. Click **Identify**: an M73 answers with something like `8D0920900M KOMBI+WEGFAHRS. M73 D56`.

| Cluster | Identify | Full backup | Options |
|---|---|---|---|
| **8D0920900M D56** (A4 B5, software V7.95) | Yes | Yes | Yes |
| Other M73 with 128 KB of flash | Yes | Yes, untested | Not yet |
| M73 with 64 KB (early TT, some New Beetles) | Yes | No | No |
| Locked M73 (some later TTs, possibly others) | Yes | No | No |

Locked clusters are left alone on purpose: unlocking them means writing a byte to the EEPROM.

**You have another 128 KB M73?** Try **Full backup**, which only reads. If it works, open an issue with the part number, the `D` or `V` index and the car. **Do not attach the dump**: it contains immobiliser data and often your VIN.

## Quick start

You need Windows with .NET Framework 4.5 or later (included since Windows 8) and a KKL (K-line) cable that shows up as a COM port.

1. Ignition on, engine off, VCDS closed, laptop on mains power.
2. Pick the COM port at the top right.
3. **Full backup**. Copy the `Backups` folder somewhere safe.
4. **Read options**, then tick what you want.
5. **Write options...**, read the warning and confirm. Do not switch anything off until it is done. The cluster restarts several times.

## The buttons

| Button | What it does | Risk |
|---|---|---|
| **Identify** | Asks the cluster for its part number, coding and WSC. | None, nothing is loaded |
| **Read options** | Shows the mileage, the state of the flash and the installed options. Saves the EEPROM. | Read only, the cluster restarts |
| **Full backup** | Saves the flash (128 KB) and the EEPROM (2 KB), checked by CRC. | Read only, the cluster restarts |
| **Open a dump** | Shows the options found in a saved flash dump. No car needed. | None |
| **Write options...** | Turns the ticked options on and the others off. Appears when you change a box. | **Writes.** Nothing is erased |
| **Erase and rewrite...** (experimental) | Cleans the options area and writes only the ticked options. Appears once options are installed. | **Erases.** See below |
| **Finish the rewrite...** | Completes a rewrite that was interrupted. Appears only in that case. | **Erases** |

Everything that writes shows a warning first. Its button stays disabled until you tick a box saying that you accept the risk.

<img src="docs/warning.png" width="380" alt="Warning shown before erasing">

Backups and logs go to the `Backups` folder next to the program.

## The options

- **Needle sweep**: both needles sweep when the ignition is turned on. It stops at once if the engine runs or the car moves.
- **Needle lighting**: the needles light up with the ignition, even with the headlights off.
- **Trip computer**: brings to the **half FIS** (the small centre display) what normally requires a full FIS cluster. It uses the lower strip of the display, which is empty on manual gearbox cars. The outside temperature stays on top.

The trip reset button drives the trip computer. A short press shows the next page, a 1.5 second press resets the trip and the averages.

| Page | Shows |
|---|---|
| Range | Fuel left divided by the consumption of the last 60 km or so, rounded to 10 km |
| Average consumption | L/100 km since the last trip reset, after 300 m |
| Current consumption | L/100 km, or L/h below about 14 km/h. Updated every second |
| Distance | Same value as the trip meter |
| Average speed | Time spent standing still is not counted |

Consumption comes from the engine ECU over CAN. If yours does not send it, those pages show dashes.

## Erase and rewrite

> **Experimental.** So far this has only been done on one real cluster, and that one already had the guard. Installing the guard with this tool has only been run on a simulated cluster. If you go first, you take a real risk.

**You do not need this to install the options.** *Write options* only fills blank areas, and each change uses one of about 22 slots. Rewriting gives the slots back and removes leftovers of earlier changes.

1. **Full backup.** The new content is built from your own backup and checked against known CRCs. The tool ships no stock firmware.
2. **Start-up guard**, first time only. This small routine checks the flash at every start. If the firmware is incomplete, it starts the factory loader, so that the cluster can still be reached over OBD.
3. **Rehearsal** on your cluster, cable and laptop, including a simulated failure. Nothing is erased.
4. **Erase and write**, about 2 minutes. The cluster stays dark, this is normal.

It takes about 9 minutes the first time. Connect a battery charger to the car.

The guard changes the start address of the cluster and stays there for good. If that one write fails, only BDM can bring the cluster back. *Write options* never installs it.

You cannot write a file of your choice. This is deliberate: the wrong file would leave the cluster dead.

## If something goes wrong

| What you see | What to do |
|---|---|
| The cluster does not answer | Ignition on, right COM port, VCDS closed. Then try again |
| The cluster is frozen after a read or *Write options* | Disconnect the car battery for a minute, then use **Read options** |
| *Write options* stopped halfway | Use **Read options**, then **Write options...** again. Every intermediate state can start |
| "Connection lost" during a rewrite | Leave everything on. The tool looks for the cluster and carries on |
| The tool is still looking after a minute | Leave it running, disconnect the car battery for 10 seconds, then reconnect it |
| The tool or the laptop was switched off during a rewrite | Start the tool again and click **Finish the rewrite...**. It needs `rewrite_pending.bin` from the `Backups` folder |
| "Unknown content" | Nothing can be written. Keep your backups and logs |

## How it works

- A small program is loaded into the cluster's RAM over KW1281. It does the reading and the flash programming.
- Before writing, the tool checks the part number, the chip and the CRC of all 8 flash pages. Anything unknown is refused.
- The options go into blank areas of flash page 0. The code is written first and does nothing. The last write, a single word, switches it on.
- Every write is timed, read back and compared before the next one.
- The rev counter follows a curve fitted from video, so that it stays in sync with the slower speedometer needle.
- Mileage and immobiliser data live in the EEPROM. The tool never writes to it.

| File | Contents |
|---|---|
| `Firmware.cs` | Sweep, lighting, RAM programs, known states |
| `Trip.cs` | Trip computer (machine code) |
| `Rewrite.cs` | Guard, rehearsal, erase and rewrite (RAM programs as machine code) |
| `Engine.cs` | Protocol, reads and writes |
| `Asm.cs` | Tiny CPU12 assembler |
| `MainForm.cs`, `Controls.cs` | Interface |

To build it, run `build.cmd`. It uses the C# compiler that comes with Windows.

## Risks

This modifies the firmware of your instrument cluster. A failed write can leave it dead until it is reprogrammed over BDM. The options, the guard and the rewrite procedure were developed on a single car, and failures were tested on a simulated cluster. The guard was first installed on that car with test programs that contain the same code. Its installation by this tool has only been run on the simulated cluster. Use it at your own risk.

Do not post your dumps or logs. They contain stock firmware, immobiliser data and possibly your VIN.

## Credits

The KW1281 protocol, the RAM loading sequence and the list of M73 versions come from [kw1281test](https://github.com/gmenounos/kw1281test) by Greg Menounos (MIT, see `LICENSE_kw1281test.txt`).

Not affiliated with Audi, Volkswagen or Magneti Marelli.
