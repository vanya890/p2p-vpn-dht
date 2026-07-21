import { useEffect, useRef, memo } from 'react';

interface Props {
  children: React.ReactNode;
  title?: string;
  describedBy?: string;
  onClose: () => void;
}

function Modal({ children, title, describedBy, onClose }: Props) {
  const ref = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const handler = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    document.addEventListener('keydown', handler);
    return () => document.removeEventListener('keydown', handler);
  }, [onClose]);

  useEffect(() => {
    const prevActive = document.activeElement as HTMLElement;
    ref.current?.focus();
    return () => prevActive?.focus();
  }, []);

  return (
    <div
      className="fixed inset-0 z-[100] flex items-center justify-center p-4"
      onClick={onClose}
    >
      <div className="fixed inset-0 bg-black/60 backdrop-blur-sm transition-opacity" />
      <div
        ref={ref}
        role="dialog"
        aria-modal="true"
        aria-labelledby={describedBy}
        aria-label={title}
        tabIndex={-1}
        className="relative z-10 w-full max-w-lg rounded-xl bg-[#313338] shadow-2xl outline-none"
        onClick={(e) => e.stopPropagation()}
      >
        {children}
      </div>
    </div>
  );
}

export default memo(Modal);

export type ModalProps = Props;
