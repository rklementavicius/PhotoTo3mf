import { Component, type ErrorInfo, type ReactNode } from 'react';

interface Props {
  children: ReactNode;
}

interface State {
  hasError: boolean;
  message: string;
}

export class ErrorBoundary extends Component<Props, State> {
  state: State = { hasError: false, message: '' };

  static getDerivedStateFromError(error: Error): State {
    return { hasError: true, message: error?.message || 'Netikėta sąsajos klaida' };
  }

  componentDidCatch(error: Error, info: ErrorInfo) {
    console.error('PhotoTo3mf UI Error:', error, info);
  }

  render() {
    if (this.state.hasError) {
      return (
        <div className="flex min-h-screen flex-col items-center justify-center bg-[#0b0f17] p-6 text-center text-slate-100">
          <div className="max-w-md space-y-3 rounded-2xl border border-rose-500/40 bg-slate-900 p-6 shadow-2xl">
            <h2 className="text-base font-bold text-rose-300">Įvyko programos klaida</h2>
            <p className="text-xs text-slate-300">{this.state.message}</p>
            <button
              type="button"
              onClick={() => window.location.reload()}
              className="rounded-lg bg-cyan-500 px-4 py-2 text-xs font-bold text-slate-950 hover:bg-cyan-400"
            >
              Perkrauti PhotoTo3mf Studio
            </button>
          </div>
        </div>
      );
    }
    return this.props.children;
  }
}
