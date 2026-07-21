import { Component, ReactNode, memo } from 'react';
import { AlertCircle } from 'lucide-react';

interface Props {
  children: ReactNode;
  fallback?: ReactNode;
}

interface State {
  hasError: boolean;
  error: Error | null;
}

class ErrorBoundaryClass extends Component<Props, State> {
  constructor(props: Props) {
    super(props);
    this.state = {
      hasError: false,
      error: null
    };
  }

  static getDerivedStateFromError(error: Error): State {
    return {
      hasError: true,
      error
    };
  }

  componentDidCatch(error: Error, errorInfo: React.ErrorInfo) {
    console.error('ErrorBoundary caught an error:', error, errorInfo);
  }

  handleReset = () => {
    this.setState({
      hasError: false,
      error: null
    });
  };

  render() {
    if (this.state.hasError) {
      if (this.props.fallback) {
        return this.props.fallback;
      }
      
      return (
        <div className="min-h-screen bg-[#313338] flex items-center justify-center p-4">
          <div className="max-w-md w-full bg-[#2b2d31] rounded-xl p-6 border border-[#ed4245]/20">
            <div className="flex items-center gap-3 mb-4">
              <AlertCircle size={24} className="text-[#ed4245]" />
              <h2 className="text-xl font-bold text-white">Something went wrong</h2>
            </div>
            
            <div className="bg-[#1e1f22] rounded-lg p-4 mb-6">
              <p className="text-sm text-[#ed4245] font-mono break-all">
                {this.state.error?.message}
              </p>
            </div>
            
            <div className="space-y-3">
              <button
                onClick={this.handleReset}
                className="w-full py-2.5 bg-[#5865f2] hover:bg-[#4752c4] text-white rounded-lg font-medium transition-colors"
              >
                Try again
              </button>
              <button
                onClick={() => window.location.href = '/'}
                className="w-full py-2.5 bg-white/5 hover:bg-white/10 text-gray-300 rounded-lg font-medium transition-colors"
              >
                Go to home
              </button>
            </div>
          </div>
        </div>
      );
    }

    return this.props.children;
  }
}

export default memo(ErrorBoundaryClass);
