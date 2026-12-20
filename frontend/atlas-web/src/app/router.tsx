import { createBrowserRouter } from 'react-router'
import { LandingPage } from '@/pages/landing/LandingPage'
import { allNavItems } from './navigation'

// The landing page is eager (first paint); everything behind it is split into its own chunk.
const moduleRoutes = allNavItems
  .filter((item) => item.milestone !== null)
  .map((item) => ({
    path: item.path.slice(1),
    lazy: async () => {
      const { ModulePage } = await import('@/pages/ModulePage')
      return { Component: () => <ModulePage item={item} /> }
    },
  }))

export const router = createBrowserRouter([
  { path: '/', element: <LandingPage /> },
  { path: '/sign-in', lazy: async () => ({ Component: (await import('@/pages/SimplePages')).SignInPage }) },
  {
    lazy: async () => ({ Component: (await import('@/components/shell/AppShell')).AppShell }),
    children: [
      ...moduleRoutes,
      { path: 'settings', lazy: async () => ({ Component: (await import('@/pages/SettingsPage')).SettingsPage }) },
      { path: '*', lazy: async () => ({ Component: (await import('@/pages/SimplePages')).NotFoundPage }) },
    ],
  },
])
