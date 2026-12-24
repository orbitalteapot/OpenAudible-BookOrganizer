import { useCallback, useState } from 'react';
import { isUnanswered } from '../../api';
import { useLatest } from '../../hooks';
import { CSV_FIELD } from '../../paths';
import usePathPicker from '../sort/PathPicker';

/**
 * Choosing the export from the Library page: `choose` asks for it and saves it, `dialog` is what to
 * render for a picker that is part of the page, and `refusalText` says why the last choice was refused
 * when that is not about the export itself: saving a new export checks every folder, and an unplugged
 * destination or a settings file that cannot be written would otherwise leave the click looking as if it
 * did nothing. `refusalCode` is the code the refusal came with.
 */
export default function useChooseExport({ settings, update, fieldErrors, reload, isElectron }) {
  const { pick, dialog } = usePathPicker(isElectron);
  // The refusal (`error`), with the export it was for (`path`), and the settings on screen when it came
  // back (`settingsThen`).
  const [refusal, setRefusal] = useState(null);
  const latestSettings = useLatest(settings);
  const csvPath = settings.csvPath;

  const choose = useCallback(async () => {
    const path = await pick(CSV_FIELD, csvPath);
    if (!path) return;
    setRefusal(null);
    // A different export is loaded as soon as the saved path changes; the same one is just re-read.
    if (path === csvPath) {
      reload();
      return;
    }
    const refused = await update({ csvPath: path });
    // One about the export itself is already shown, as the Folders card shows it.
    if (refused && refused.field !== CSV_FIELD.field) {
      setRefusal({ error: refused, path, settingsThen: latestSettings.current });
    }
  }, [pick, csvPath, reload, update, latestSettings]);

  // A refusal about a folder is shown for as long as `fieldErrors` holds it, so it goes once the drive
  // is plugged back in, as it does on the Folders card, and stops hiding what is wrong with the export.
  // Any other goes once the export turns out to be saved after all (a save that timed out may have
  // been), or, when it got no answer, once the backend answers again.
  const moot =
    refusal && (csvPath === refusal.path || (isUnanswered(refusal.error) && settings !== refusal.settingsThen));
  const refusalText = moot
    ? null
    : refusal?.error.field
      ? fieldErrors[refusal.error.field]
      : refusal?.error.message;

  return { choose, dialog, refusalText, refusalCode: refusalText ? refusal.error.code : null };
}
