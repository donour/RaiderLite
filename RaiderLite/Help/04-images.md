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

Saving recalculates every checksum the definition lists. It doesn't update the CRC of a Lotus
calibration: see [Setting the CRC](#set-crc). The image is written to a temporary file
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

Like the save commands, it acts on the image of the active table window, or on the image selected
in the **Tables** tab. The top of the dialog names the image.

| Setting | What it does |
|---|---|
| **CRC covers** | The bytes the CRC is calculated over (see [What the CRC covers](#crc-range)). |
| **CRC now** | The CRC of those bytes as they are now, including unsaved changes. |
| **CVN now** | The calibration verification number set in the calibration, and its address: the CRC that the ECU expects. It's the same whichever range **CRC covers** is set to. It says "not in the definition" when the definition doesn't show where the CVN is. |
| **Bytes to change** | The unused bytes the definition knows about (see [Choosing the bytes](#crc-bytes)), or **Enter an address** to use any others. |
| **Address** | The offset in the image of the first of the two bytes, in hex. You can type here after choosing **Enter an address**. |
| **Desired CRC** | The CRC you want, in hex, up to FFFF. It starts as the CVN, if the image has one. |
| **New values** | What the two bytes will change from and to, or "No change needed" if the CRC is already the one you want. |

Click **Update** to change the bytes. The dialog stays open and **CRC now** shows the result. The
change is one undo step, and like any edit it isn't in the file until you save the image.

Set the CRC last: any later edit changes it again. So does saving, if the definition lists
checksums for RaiderLite to recalculate.

### Matching the CVN

The ECU calculates the CRC of a Lotus calibration and compares it with the CVN stored there. If
they differ, a T6 ECU won't start the engine unless the calibration is unlocked. Editing a table
changes the CRC but not the CVN, and saving doesn't bring them back in line.

To make them match, leave **Desired CRC** at the CVN and click **Update**. **CRC now** and **CVN
now** then show the same number. The dialog warns you if you ask for a CRC that differs from the
CVN.

### Choosing the bytes {#crc-bytes}

**Bytes to change** lists the tables with "unused" in their name, one entry for each:

- A table of more than two bytes uses two of them.
- A single unused byte is listed only if the next byte is unused too.
- Bytes that a table without "unused" in its name also covers are left out.

If the list has nothing suitable, choose **Enter an address**. The dialog then warns you if the
bytes belong to a table that is in use, or if no table covers them. You can't use bytes outside
the range the CRC covers, or bytes of a table you can't edit (see
[Read-only tables](editing#read-only-tables)).

> **Warning:** changing bytes that the ECU does use changes how the engine runs. Before you use an
> address of your own, check that nothing reads it.

### What the CRC covers {#crc-range}

The CRC is CRC-16/ARC, which Lotus T4e and T6 ECUs use. For a Lotus calibration there are two
ranges to choose from:

- **Calibration** is what the ECU checks: everything from 0x20, after the part number and date, up
  to the CVN. RaiderLite finds the CVN from the definition's "cvn", "CRC stored" or "unlock magic"
  table.
- **Whole image** is every byte of the file. The ECU doesn't use this one.

Other images only offer the whole image. So do Lotus learned data, and calibrations whose
definition has none of those tables.

## Read-only images

When other revisions in the tune library are based on a revision, that revision is locked. Its
image opens read-only, with a bar above the tables saying why and a **New Revision** button.
**Tools > Set CRC** offers to make a new revision too, instead of opening. See
[Locked revisions](tunes#locked-revisions).
