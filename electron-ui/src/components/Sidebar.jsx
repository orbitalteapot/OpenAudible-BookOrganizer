import { useRef, useState } from 'react';
import { CalendarClock, FolderTree, History, Library, Monitor, Moon, Sun } from 'lucide-react';
import Logo from '../brand/Logo';
import { shortVersion } from '../format';
import { isRunning } from '../hooks';
import RunPill from './RunPill';
import Button from './ui/Button';
import Menu from './ui/Menu';
import UpdateDialog from './update/UpdateDialog';
import UpdateNotice from './update/UpdateNotice';

const NAV_ITEMS = [
  { id: 'library', label: 'Library', icon: Library },
  { id: 'sort', label: 'Sort', icon: FolderTree },
  { id: 'automation', label: 'Automation', icon: CalendarClock },
  { id: 'history', label: 'History', icon: History },
];

/** The pages in the order they are listed; the app opens on the first. */
export const PAGES = NAV_ITEMS.map(({ id }) => id);
export const PAGE_LABELS = Object.fromEntries(NAV_ITEMS.map(({ id, label }) => [id, label]));

const THEMES = [
  { value: 'system', label: 'System', icon: Monitor },
  { value: 'light', label: 'Light', icon: Sun },
  { value: 'dark', label: 'Dark', icon: Moon },
];

function NavItem({ label, icon: Icon, active, onClick }) {
  return (
    <button
      type="button"
      onClick={onClick}
      aria-current={active ? 'page' : undefined}
      className={[
        'flex w-full flex-col items-center justify-center gap-1 rounded py-2 text-2xs transition-colors duration-150',
        'lg:h-control lg:flex-row lg:justify-start lg:gap-3 lg:px-3 lg:py-0 lg:text-sm',
        active ? 'bg-raised font-semibold text-fg' : 'font-medium text-fg-muted hover:bg-raised/60 hover:text-fg',
      ].join(' ')}
    >
      <Icon size={18} className={`shrink-0 ${active ? 'text-accent' : ''}`} aria-hidden="true" />
      {label}
    </button>
  );
}

function ThemeMenu({ theme, onChange }) {
  const current = THEMES.find(({ value }) => value === theme) ?? THEMES[0];

  return (
    <Menu
      label="Theme"
      items={THEMES.map((option) => ({
        ...option,
        checked: option.value === current.value,
        onSelect: () => onChange(option.value),
      }))}
      renderButton={(props) => (
        <Button
          variant="ghost"
          icon={current.icon}
          aria-label={`Theme: ${current.label}`}
          title={`Theme: ${current.label}`}
          className="px-0 max-lg:w-control lg:px-2"
          {...props}
        >
          <span className="hidden lg:inline">{current.label}</span>
        </Button>
      )}
    />
  );
}

/**
 * The app's name, its pages, and what is true on every page: a sort in progress, the theme, the version.
 *
 * One set of elements, laid out three ways: a sidebar on a wide window; a narrow rail, with the names
 * under the icons, on a small one; and on a phone, whose top edge a thumb does not reach, the pages in a
 * bar along the bottom and the rest in one along the top. There this element takes no part in the
 * layout (`contents`) and its three parts are placed straight in the app's grid.
 */
export default function Sidebar({
  currentPage,
  onPageChange,
  onShowProgress,
  runStatus,
  theme,
  onThemeChange,
  updateState,
  settingsState,
}) {
  const version = settingsState.settings?.version;
  const runActive = isRunning(runStatus);
  const [updateOpen, setUpdateOpen] = useState(false);
  const versionRef = useRef(null);

  return (
    <div className="contents sm:flex sm:w-24 sm:shrink-0 sm:flex-col sm:border-r sm:border-line lg:w-56">
      <div className="flex h-14 min-w-0 items-center gap-3 border-b border-line px-4 sm:justify-center sm:border-0 sm:pt-2 lg:justify-start lg:px-5">
        <Logo size={26} className="text-accent" />
        <span className="title truncate text-lg sm:hidden lg:block">Book Organizer</span>
      </div>

      <nav
        aria-label="Main"
        className="col-span-2 row-start-3 border-t border-line px-2 pb-[max(0.25rem,env(safe-area-inset-bottom))] pt-1 sm:flex-1 sm:border-0 sm:py-3 lg:px-3"
      >
        <ul className="flex gap-1 sm:flex-col">
          {NAV_ITEMS.map(({ id, label, icon }) => (
            <li key={id} className="flex-1">
              <NavItem label={label} icon={icon} active={currentPage === id} onClick={() => onPageChange(id)} />
            </li>
          ))}
        </ul>
      </nav>

      <div className="flex h-14 items-center gap-2 border-b border-line px-3 sm:h-auto sm:flex-col sm:border-0 sm:px-2 sm:pb-4 lg:items-stretch lg:px-3">
        <RunPill status={runStatus} onOpen={onShowProgress} />
        {version && <UpdateNotice updateState={updateState} onOpen={() => setUpdateOpen(true)} />}
        <div className="flex items-center gap-1 sm:flex-col lg:flex-row lg:justify-between">
          <ThemeMenu theme={theme} onChange={onThemeChange} />
          {/* Leads to the newest version even when there is no notice of it, because it was skipped or
              nothing looks for it. The bar at the top of a phone has no room for it during a sort. */}
          {version && (
            <button
              ref={versionRef}
              type="button"
              onClick={() => setUpdateOpen(true)}
              aria-label={`Version ${shortVersion(version)}: updates`}
              title={`Version ${version}`}
              className={[
                'tabular h-control rounded px-2 text-2xs text-fg-subtle transition-colors duration-150 hover:bg-raised hover:text-fg',
                runActive ? 'max-sm:hidden' : '',
              ].join(' ')}
            >
              v{shortVersion(version)}
            </button>
          )}
        </div>
      </div>

      {version && (
        <UpdateDialog
          open={updateOpen}
          onClose={() => setUpdateOpen(false)}
          updateState={updateState}
          settingsState={settingsState}
          runActive={runActive}
          returnFocusRef={versionRef}
        />
      )}
    </div>
  );
}
