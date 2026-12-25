import { Component } from 'react';
import { RefreshCw } from 'lucide-react';
import Logo from '../brand/Logo';
import { isDesktop } from '../mode';
import TitleBar from './TitleBar';
import Button from './ui/Button';
import { EmptyState } from './ui/Surface';

function Stopped() {
  return (
    <div role="alert" className="flex min-h-0 flex-1">
      <EmptyState
        figure={<Logo size={56} className="text-accent" />}
        title="This page stopped working"
        description="Reload it to go on. Your books and settings are not affected, and a sort that is running carries on."
      >
        <Button variant="primary" icon={RefreshCw} onClick={() => window.location.reload()}>
          Reload
        </Button>
      </EmptyState>
    </div>
  );
}

/**
 * What is shown in place of `children` when drawing them fails: without it React takes the whole page
 * away, and with it the only way to go anywhere else.
 *
 * `wholeApp` is for the one around everything, which also has to bring the desktop window's title bar:
 * the window is frameless, so it could otherwise not be moved or closed.
 */
export default class ErrorBoundary extends Component {
  state = { failed: false };

  static getDerivedStateFromError() {
    return { failed: true };
  }

  render() {
    if (!this.state.failed) return this.props.children;
    if (!this.props.wholeApp) return <Stopped />;

    return (
      <div className="flex h-full flex-col bg-canvas">
        {isDesktop() && <TitleBar />}
        <Stopped />
      </div>
    );
  }
}
