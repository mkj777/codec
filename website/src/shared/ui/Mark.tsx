export const Mark = ({ className = 'size-10' }: { className?: string }) => (
  <svg viewBox="0 0 40 40" className={className} aria-hidden="true">
    <circle cx="20" cy="18" r="13" className="fill-sun transition-transform duration-500 ease-settle group-hover:translate-y-2" />
    <path fill="currentColor" d="M2 18.500a1.500 1.500 0 0 1 1.500-1.500h4a1.500 1.500 0 0 1 1.500 1.500V36H2zM11 24a1 1 0 0 1 1-1h3a1 1 0 0 1 1 1v12h-5zM18 27a1 1 0 0 1 1-1h6a1 1 0 0 1 1 1v9h-8zM28 22a1 1 0 0 1 1-1h2a1 1 0 0 1 1 1v14h-4zM34 16.500a1.500 1.500 0 0 1 1.500-1.500h2a1.500 1.500 0 0 1 1.500 1.500V36h-5z" />
  </svg>
);
