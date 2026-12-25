import { FileSpreadsheet, FolderOpen, FolderOutput } from 'lucide-react';
import { canChoosePaths, describePath, PATH_FIELDS, RUN_ACTIVE_PATH_REASON } from '../../paths';
import { PathField } from '../ui/Field';
import { Card } from '../ui/Surface';
import usePathPicker from './PathPicker';

const ICONS = { csvPath: FileSpreadsheet, sourcePath: FolderOpen, destinationPath: FolderOutput };

/** Why a path cannot be changed right now, or null when it can. */
function browseBlockedReason({ variable }, locked, runActive) {
  if (locked) return `Set by the server's ${variable} setting.`;
  if (runActive) return RUN_ACTIVE_PATH_REASON;
  return null;
}

/**
 * The export and the two folders. A path picked here is saved straight away; when the backend
 * refuses it, the row keeps the path that is saved and shows why underneath.
 *
 * `errors` maps a field to its last error, from saving it or from a sort refused because of it.
 * `onPicked(field)` is told before a new path is saved, so an error about the old one can go.
 */
export default function FoldersCard({ settings, update, errors, runActive, isElectron, onPicked }) {
  const { pick, dialog } = usePathPicker(isElectron);
  // The desktop app keeps the button on a path the server sets, to say why it is off.
  const browsable = isElectron || canChoosePaths(settings, isElectron);

  const browse = async (pathField) => {
    const { field } = pathField;
    const path = await pick(pathField, settings[field], { sortsOnItsOwn: settings.schedule.mode !== 'off' });
    if (!path) return;
    onPicked(field);
    await update({ [field]: path });
  };

  return (
    <Card title="Folders">
      <div className="space-y-4">
        {PATH_FIELDS.map((path) => {
          const status = describePath(path, settings, errors[path.field], isElectron);
          const blocked = browseBlockedReason(path, settings.locks?.paths, runActive);

          return (
            <PathField
              key={path.field}
              label={path.label}
              description={path.description}
              icon={ICONS[path.field]}
              value={settings[path.field]}
              status={status}
              onBrowse={browsable ? () => browse(path) : undefined}
              browseLabel={`Browse for the ${path.noun}`}
              browseBlockedReason={blocked}
            />
          );
        })}
      </div>
      {dialog}
    </Card>
  );
}
