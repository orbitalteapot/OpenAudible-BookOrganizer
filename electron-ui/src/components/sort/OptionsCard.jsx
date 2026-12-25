import { Feather, Gauge, ShieldCheck, Zap } from 'lucide-react';
import { Field } from '../ui/Field';
import SegmentedControl from '../ui/SegmentedControl';
import { Card } from '../ui/Surface';
import Switch from '../ui/Switch';

const COMPARISON_MODES = [
  {
    value: 'quick',
    label: 'Quick',
    icon: Gauge,
    description: 'Replaces a book when its size or sampled contents differ. Fast enough to run every time.',
  },
  {
    value: 'full',
    label: 'Verify contents',
    icon: ShieldCheck,
    description: 'Compares every byte, so a re-release of identical size is still caught. Slower.',
  },
];

const copySpeeds = (booksAtOnce) => [
  {
    value: 'normal',
    label: 'Normal',
    icon: Zap,
    description: booksAtOnce > 1 ? `Copies up to ${booksAtOnce} books at once.` : 'One book at a time on this server, the same as Gentle.',
  },
  {
    value: 'gentle',
    label: 'Gentle',
    icon: Feather,
    description: 'One book at a time. Use for network drives and USB disks.',
  },
];

// Changing an option while a sort runs is fine: the run keeps the options it started with.
const RUNNING_NOTE = 'Changes apply from the next sort.';

function OptionField({ label, field, options, settings, update, saving, error, runActive }) {
  const selected = options.find((option) => option.value === settings[field]) ?? options[0];
  const hint = (
    <>
      <span className="block">{selected.description}</span>
      {runActive && <span className="block">{RUNNING_NOTE}</span>}
      {error && <span className="block text-critical">{error}</span>}
    </>
  );

  return (
    <Field label={label} hint={hint} group>
      {(_, hintId) => (
        <SegmentedControl
          label={label}
          value={selected.value}
          options={options}
          describedBy={hintId}
          // The value only moves when the backend replies, so an arrow pressed before then would
          // count from the old value and could choose the option just left.
          disabled={saving}
          onChange={(value) => update({ [field]: value })}
        />
      )}
    </Field>
  );
}

/** What else a sort puts beside a book's audio. Turning one off leaves the files that are already there. */
const EXTRAS = [
  {
    field: 'copyCovers',
    label: 'Copy cover pictures',
    description: 'Puts the cover beside the audio file, for books OpenAudible has a picture of.',
  },
  {
    field: 'writeDetails',
    label: 'Write details files',
    description:
      'Adds a small .opf file with the author, narrator, series and description, which Audiobookshelf and Calibre can read.',
  },
];

/** How a sort checks and copies books, and what it adds to their folders. */
export default function OptionsCard({ settings, update, saving, fieldErrors, runActive }) {
  return (
    <Card title="Options" className="xl:col-span-2">
      <div className="grid gap-x-10 gap-y-5 xl:grid-cols-2">
        <div className="space-y-5">
          <OptionField
            label="Update check"
            field="comparisonMode"
            options={COMPARISON_MODES}
            settings={settings}
            update={update}
            saving={saving}
            error={fieldErrors.comparisonMode}
            runActive={runActive}
          />
          <OptionField
            label="Copy speed"
            field="copySpeed"
            options={copySpeeds(settings.booksAtOnce)}
            settings={settings}
            update={update}
            saving={saving}
            error={fieldErrors.copySpeed}
            runActive={runActive}
          />
        </div>

        <div role="group" aria-label="Also add to each book's folder" className="space-y-5 border-t border-line pt-5 xl:border-l xl:border-t-0 xl:pl-10 xl:pt-0">
          {EXTRAS.map(({ field, label, description }) => (
            <div key={field}>
              <Switch
                label={label}
                description={description}
                checked={Boolean(settings[field])}
                disabled={saving}
                onChange={(value) => update({ [field]: value })}
              />
              {fieldErrors[field] && (
                <p role="alert" className="mt-1 text-xs text-critical">
                  {fieldErrors[field]}
                </p>
              )}
            </div>
          ))}
        </div>
      </div>
    </Card>
  );
}
