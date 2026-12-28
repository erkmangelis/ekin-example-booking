import { useEffect, useState } from 'react';
import { BookingFlow } from './customer/BookingFlow';
import { ManageBooking } from './customer/ManageBooking';
import { EkinBar } from './demo/EkinBar';
import { onDemoExpired, startDemo } from './lib/api';
import { usePath } from './lib/router';
import { OwnerApp } from './owner/OwnerApp';
import { ToastProvider } from './ui/Toast';

export function App() {
  const path = usePath();
  const [ready, setReady] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);

  useEffect(() => {
    // The demo hands this tab its own copy of the data; a real deployment answers 404 and runs as is.
    startDemo().then(() => setReady(true), (e: Error) => setProblem(e.message));
    onDemoExpired(() => {
      sessionStorage.clear();
      void startDemo(true).then(() => location.reload());
    });
  }, []);

  if (problem) {
    return <div className="center-page"><div className="card pad stack" style={{ maxWidth: 420, textAlign: 'center' }}><h2>The demo is not available</h2><p className="muted">{problem}</p><button type="button" className="btn primary" onClick={() => location.reload()}>Try again</button></div></div>;
  }
  if (!ready) return null;

  const manage = /^\/b\/([A-Za-z0-9_-]+)$/.exec(path);
  return (
    <ToastProvider>
      <a href="#main" className="sr-only">Skip to content</a>
      <EkinBar />
      {path.startsWith('/owner') ? <OwnerApp path={path.replace(/\/$/, '') || '/owner'} /> : manage ? <ManageBooking token={manage[1]!} /> : <BookingFlow />}
    </ToastProvider>
  );
}
