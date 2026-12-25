# Troubleshooting

## "Definition Not Found" when opening an image

None of the files in the definition list has a ROM ID that matches the image.

- Check that the right definition file is in **Edit > Definition Manager**.
- If you're sure which definition fits, choose **Yes** and open the image with it. See
  [When no definition matches](definitions#no-match).

## Values look like garbage

The definition doesn't fit the image: the tables are being read from the wrong places. This
often comes with checksum warnings when the image opens. Check **File > Image Properties** for
the definition that was used and any load warnings, and see
[How a definition is chosen](definitions#how-a-definition-is-chosen).

## Checksums don't match when opening

RaiderLite checks the image's checksums when it opens. Checksums that don't match are
recalculated when you save, so an image edited by a tool that didn't update them is fixed by
saving it. Checksums that can't be checked at all are listed and left alone when you save; that
usually means the definition doesn't fit the image. See [Saving](images#saving).

## The engine won't start after flashing a Lotus calibration

The calibration's CRC may not match its CVN. Editing any table changes the CRC, and saving doesn't
correct it. Open the image and choose **Tools > Set CRC**: if **CRC now** and **CVN now** differ,
click **Update**, then save and flash the image again. See [Matching the CVN](images#matching-the-cvn).

## A table can't be edited

The caption under the table's data says why. See
[Read-only tables](editing#read-only-tables).

If the table isn't read-only but some cells stay unchanged and the status bar says "left
unchanged", the definition's scaling gives no valid raw value for what you typed. Try a different
value, or check the scaling's `to_byte` expression in the definition.

## A table is missing from the list

- It may be above your user level: raise it in **View > User Level**, or tick **View > Display
  High Level Tables**.
- The filter box above the list may still contain text. Press **Esc** in it to clear it.
- If the definition gives the table no address, the table isn't created (as in RomRaider).

## "Revision Locked"

Other revisions are based on this revision, so its image can't change. Make a new revision from
it. See [Locked revisions](tunes#locked-revisions).

## A message about the settings when starting {#settings-message}

- **Some settings aren't valid.** RaiderLite uses the defaults for the settings it lists and keeps
  all the others. For a list, such as the definition files, only the bad entries are left out.
- **The settings file is damaged.** Nothing in it can be read, so every setting has its default. Add
  your definitions again in **Edit > Definition Manager**.
- **The settings file couldn't be opened.** Another program may be using it. RaiderLite leaves the
  file alone and doesn't save changes to the settings. Close RaiderLite and start it again.

In the first two cases the file as it was is kept next to the settings file, as
`settings.damaged.json`. You can open it in a text editor to look up what you had.

## Starting afresh

All settings are in `%APPDATA%\RaiderLite\settings.json`. Close RaiderLite and rename or delete
that file to go back to the defaults. You'll need to add your definitions again.
