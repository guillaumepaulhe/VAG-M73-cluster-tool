# VAG M73 Cluster Tool

Identifies and backs up Magneti Marelli **M73** instrument clusters over OBD, and adds a needle sweep to the Audi A4 B5 one. No desoldering, no BDM.

![Screenshot](docs/screenshot.png)

## Supported clusters

The M73 was fitted to the Audi A4 B5, A3 8L, A6 C5 and TT 8N, and to the VW New Beetle. The part number is not enough to tell, since some were also made by VDO. Click **Identify**: an M73 answers with something like `8D0920900M KOMBI+WEGFAHRS. M73 D56`.

| Cluster | Identify | Back up | Read, options |
|---|---|---|---|
| **8D0920900M D56** (A4 B5, software V7.95) | Yes | Yes | Yes |
| Other M73 with 128 KB of flash | Yes | Yes, untested | Not yet |
| M73 with 64 KB (early TT, some New Beetles) | Yes | No | No |
| Locked M73 (some later TTs, possibly others) | Yes | No | No |

Locked clusters are left alone on purpose: unlocking them means writing a byte to the EEPROM.

Before writing, the tool checks the part number and the CRC of all 8 flash pages. It never writes to anything but the 8D0920900M D56.

### Is yours an M73 with 128 KB?

Click **Back up**. It only reads. If it works, open an issue with the part number, the `D` or `V` index and the car. **Do not attach the dump**: it contains immobiliser data and often your VIN.

You need Windows with .NET Framework 4.5 or later (included since Windows 8) and a KKL (K-line) cable that shows up as a COM port.

## What the buttons do

| Button | What it does | Cluster |
|---|---|---|
| **Identify** | Asks the cluster for its part number, coding and WSC. | Read only, does not restart. Works on any M73 |
| **Read** | Shows the mileage, the state of the flash and the installed options. Saves the EEPROM. About 10 seconds. | Read only, restarts at the end. 8D0920900M D56 only |
| **Back up** | Saves the full flash (128 KB) and EEPROM (2 KB), checked by CRC. About 3 minutes. | Read only, restarts. Any 128 KB M73 |
| **Open file** | Shows the options found in a saved 128 KB flash dump. No car needed. | Not used |
| **Install** | Writes the needle sweep, then reads everything back. Appears after a Read. | Writes, restarts several times |

Backups and logs go to the `Backups` folder next to the program.

## Installing the sweep (8D0920900M D56)

1. Ignition on, engine off, laptop on mains power, VCDS closed.
2. Pick the COM port, then **Back up**.
3. Click **Install** and do not switch anything off until it is done.

The sweep stops at once if the engine runs or the car moves.

**Disable** is permanent: this tool never erases flash, so it cannot turn the sweep back on afterwards.

## How it works

- A small program is loaded into the cluster's RAM over KW1281. It does the reading and the flash programming.
- The sweep goes into a blank area of flash page 0. Nothing is erased.
- It is switched on last, by clearing a single bit in one call instruction. Both the old and the new address are valid.
- Every write is timed, read back and compared before the next one.
- The rev counter follows a curve fitted from video, so that it stays in sync with the slower speedometer needle.

`Firmware.cs` holds the sweep and the RAM programs, `Engine.cs` the protocol, `Asm.cs` a tiny CPU12 assembler.

## Building

Run `build.cmd`. It uses the C# compiler that comes with Windows.

## Risks

This modifies the firmware of your instrument cluster. The risk is small but real: a failed write could leave the cluster dead until it is reprogrammed over BDM. Use it at your own risk.

Do not post your dumps or logs. They contain stock firmware, immobiliser data and possibly your VIN.

## Credits

The KW1281 protocol, the RAM loading sequence and the list of M73 versions come from [kw1281test](https://github.com/gmenounos/kw1281test) by Greg Menounos (MIT, see `LICENSE_kw1281test.txt`).

Not affiliated with Audi, Volkswagen or Magneti Marelli.
