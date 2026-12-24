# Images

An image is the calibration read from an ECU: a file of raw bytes. RaiderLite edits the image in
place, so what you see is what gets saved.

## Opening images

- Choose **File > Open Image** (Ctrl+O) or click **Open** on the ribbon. You can choose several
  files at once.
- **File > Open Recent** lists the last ten images.
- Drop image files on the main window.
- Image paths given on the command line open at start-up.

RaiderLite reads raw binary images (`.bin`, `.rom` and `.hex`) and Lotus `.cpt` calibrations,
which are also raw images. You can have several images open at once; each one is a top-level
entry in the **Tables** tab.

When an image opens, RaiderLite checks its checksums:

- If some don't match, it says how many are valid. They're recalculated when you save.
- If some can't be checked at all (for example, they cover bytes the image doesn't have), it
  lists them. Those aren't updated when you save, and saving asks before going ahead. This
  usually means the definition doesn't fit the image.

## Saving

- To save, choose **File > Save Image** (Ctrl+S) or click **Save** on the ribbon.
- To save under a new name, choose **File > Save Image As** (Ctrl+Shift+S). The open image then
  refers to the new file.

Saving recalculates every checksum the definition lists. The image is written to a temporary file
first, which replaces the original only once it's complete, so a failed save can't leave a
half-written file.

These commands act on the image of the active table window, or on the image selected in the
**Tables** tab.

## Closing

**File > Close Image** closes the selected image, and **Close All Images** closes them all. If an
image has unsaved changes, RaiderLite asks whether to save them first. It also asks when you
exit.

## Image properties {#properties}

To see an image's properties, choose **File > Image Properties**, or right-click the image in the
**Tables** tab. They include:

- the file, its size, and the definition used,
- everything the definition says about the ROM, such as make, model, ECU ID and memory model,
- the number of tables, and any that couldn't be read,
- the checksums, and how many of them are valid,
- whether there are unsaved changes.

## Setting the CRC {#set-crc}

**Tools > Set CRC** gives an image the CRC you choose. It works out new values for two bytes the
ECU doesn't use, so that the CRC of everything together comes out right. Any two bytes in a row
can reach any CRC, so there is always an answer.

| Setting | What it does |
|---|---|
| **CRC covers** | The bytes the CRC is calculated over (see below). |
| **CRC now** | The CRC of those bytes as they are now, including unsaved changes. |
| **CVN now** | The calibration verification number set in the calibration: the stored CRC the ECU compares with its own. Set CRC doesn't change it. It says "not in the definition" when the definition doesn't show where the CVN is. |
| **Bytes to change** | The unused bytes the definition knows about: tables with "unused" in their name. A single unused byte is listed only if the next one is unused too. Bytes that another table also covers aren't listed. Choose **Enter an address** to use any other bytes. |
| **Address** | The offset in the image of the first of the two bytes, in hex. |
| **Desired CRC** | The CRC you want, in hex. For a Lotus calibration it starts as the CRC stored in the image. |
| **New values** | What the two bytes will change from and to. |

Click **Update** to change the bytes. The dialog stays open and shows the new CRC. The change is
one undo step, and like any edit it isn't in the file until you save the image.

Set the CRC last: any later edit changes it again. So does saving, if the definition lists
checksums for RaiderLite to recalculate.

The CRC is CRC-16/ARC, which Lotus T4e and T6 ECUs use. For a Lotus calibration, **CRC covers**
offers two ranges:

- **Calibration** is what the ECU checks: everything from 0x20, after the part number and date, up
  to the stored CRC. The ECU compares its result with the stored CRC and reports it as the
  calibration verification number (CVN). RaiderLite finds the stored CRC from the definition's
  "cvn", "CRC stored" or "unlock magic" table.
- **Whole image** is every byte of the file. The ECU doesn't use this one.

Other images only offer the whole image.

> **Warning:** when you enter an address yourself, check that the ECU doesn't use those bytes. The
> dialog says which tables they belong to, or that the definition doesn't know them.

## Read-only images

When other revisions in the tune library are based on a revision, that revision is locked. Its
image opens read-only, with a bar above the tables saying why and a **New Revision** button. See
[Locked revisions](tunes#locked-revisions).
