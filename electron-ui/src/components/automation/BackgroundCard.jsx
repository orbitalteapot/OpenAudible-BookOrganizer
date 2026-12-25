import { Card } from '../ui/Surface';
import Switch from '../ui/Switch';

/**
 * Desktop only: whether automatic sorting carries on after the window is closed. Electron is told by
 * the app shell whenever these settings change.
 */
export default function BackgroundCard({ settings, update, saving }) {
  const waitsForBooks = settings.schedule.mode === 'changes';

  return (
    <Card title="When the window is closed">
      <div className="space-y-4">
        <Switch
          label="Keep running in the background"
          description={`The app stays in the system tray and ${waitsForBooks ? 'keeps looking for new books' : 'sorts on schedule'}.`}
          checked={settings.keepRunningInBackground}
          disabled={saving}
          onChange={(value) => update({ keepRunningInBackground: value })}
        />
        <Switch
          label="Start when I sign in"
          description="Starts hidden in the tray, ready for the next sort."
          checked={settings.openAtLogin}
          disabled={saving}
          onChange={(value) => update({ openAtLogin: value })}
        />
        {!settings.keepRunningInBackground && (
          <p className="text-xs text-fg-subtle">
            {waitsForBooks
              ? 'Sorts only while the app is open. Books that arrive while it is closed are sorted after you open it.'
              : 'Sorts only while the app is open. A sort missed while it is closed runs when you open it.'}
          </p>
        )}
      </div>
    </Card>
  );
}
