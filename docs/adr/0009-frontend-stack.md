# ADR-0009: Frontend stack and package manager
Status: Proposed (awaiting M0 approval) · Date: 2026-12-20

## Decision
React 19.3, Vite 8, TypeScript 7 (fall back to 6.x if tooling lags), Tailwind 4.3 with CSS-first @theme tokens, shadcn/ui (Radix) restyled to Atlas tokens, motion 15, React Router 8 (data mode, not framework mode, since the API owns the server side), TanStack Query 5, React Hook Form + Zod 4, MapLibre GL 6. npm (already installed, lockfile committed) rather than adding pnpm.

## Consequences
A conventional, well-supported stack; versions are re-verified at M1 install.
