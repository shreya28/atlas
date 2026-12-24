import { createBrowserRouter } from 'react-router'
import { LandingPage } from '@/pages/landing/LandingPage'
import { accountPaths, allNavItems } from './navigation'

const modulePage = (item: (typeof allNavItems)[number]) => ({
  path: item.path.slice(1),
  lazy: async () => {
    const { ModulePage } = await import('@/pages/ModulePage')
    return { Component: () => <ModulePage item={item} /> }
  },
})

const comingSoon = allNavItems.filter((item) => item.milestone !== null)
const auth = () => import('@/pages/auth/AuthPages')

// The landing page is eager (first paint); everything behind it is split into its own chunk.
export const router = createBrowserRouter([
  { path: '/', element: <LandingPage /> },
  { path: '/sign-in', lazy: async () => ({ Component: (await auth()).SignInPage }) },
  { path: '/sign-up', lazy: async () => ({ Component: (await auth()).SignUpPage }) },
  { path: '/check-email', lazy: async () => ({ Component: (await auth()).CheckEmailPage }) },
  { path: '/verify-email', lazy: async () => ({ Component: (await auth()).VerifyEmailPage }) },
  { path: '/forgot-password', lazy: async () => ({ Component: (await auth()).ForgotPasswordPage }) },
  { path: '/reset-password', lazy: async () => ({ Component: (await auth()).ResetPasswordPage }) },
  { path: '/privacy', lazy: async () => ({ Component: (await import('@/pages/PrivacyPage')).PrivacyPage }) },
  {
    // Outside the app's frame, so that it prints as a clean page.
    lazy: async () => ({ Component: (await import('@/components/account/RequireAccount')).RequireAccount }),
    children: [{ path: '/trips/:id/report', lazy: async () => ({ Component: (await import('@/pages/budget/ReportPage')).ReportPage }) }],
  },
  {
    lazy: async () => ({ Component: (await import('@/components/shell/AppShell')).AppShell }),
    children: [
      ...comingSoon.filter((item) => !accountPaths.has(item.path)).map(modulePage),
      { path: 'discover', lazy: async () => ({ Component: (await import('@/pages/destinations/DiscoverPage')).DiscoverPage }) },
      { path: 'destinations', lazy: async () => ({ Component: (await import('@/pages/destinations/DestinationsPage')).DestinationsPage }) },
      { path: 'map', lazy: async () => ({ Component: (await import('@/pages/map/MapPage')).MapPage }) },
      { path: 'destinations/:slug', lazy: async () => ({ Component: (await import('@/pages/destinations/DestinationPage')).DestinationPage }) },
      { path: 'u/:handle', lazy: async () => ({ Component: (await import('@/pages/profile/PublicProfilePage')).PublicProfilePage }) },
      { path: 'feed', lazy: async () => ({ Component: (await import('@/pages/community/FeedPage')).FeedPage }) },
      { path: 'guides', lazy: async () => ({ Component: (await import('@/pages/community/GuidesPage')).GuidesPage }) },
      { path: 'posts/new', lazy: async () => ({ Component: (await import('@/pages/community/ComposePage')).ComposePage }) },
      { path: 'posts/:id', lazy: async () => ({ Component: (await import('@/pages/community/PostPage')).PostPage }) },
      { path: 'collections', lazy: async () => ({ Component: (await import('@/pages/community/CollectionsPage')).CollectionsPage }) },
      { path: 'collections/:id', lazy: async () => ({ Component: (await import('@/pages/community/SharedListPage')).SharedListPage }) },
      { path: 'settings', lazy: async () => ({ Component: (await import('@/pages/SettingsPage')).SettingsPage }) },
      {
        // Pages holding a person's own data: guests are asked to sign in first.
        lazy: async () => ({ Component: (await import('@/components/account/RequireAccount')).RequireAccount }),
        children: [
          ...comingSoon.filter((item) => accountPaths.has(item.path)).map(modulePage),
          { path: 'posts/:id/edit', lazy: async () => ({ Component: (await import('@/pages/community/ComposePage')).EditPostPage }) },
          { path: 'travellers', lazy: async () => ({ Component: (await import('@/pages/community/TravellersPage')).TravellersPage }) },
          { path: 'moderation', lazy: async () => ({ Component: (await import('@/pages/community/ModerationPage')).ModerationPage }) },
          { path: 'admin/ai', lazy: async () => ({ Component: (await import('@/pages/admin/AiDashboardPage')).AiDashboardPage }) },
          { path: 'bucket-list', lazy: async () => ({ Component: (await import('@/pages/bucket-list/BucketListPage')).BucketListPage }) },
          { path: 'bucket-list/:id', lazy: async () => ({ Component: (await import('@/pages/bucket-list/CollectionPage')).CollectionPage }) },
          { path: 'trips', lazy: async () => ({ Component: (await import('@/pages/trips/TripsPage')).TripsPage }) },
          { path: 'trips/new', lazy: async () => ({ Component: (await import('@/pages/trips/NewTripPage')).NewTripPage }) },
          { path: 'trips/:id', lazy: async () => ({ Component: (await import('@/pages/trips/TripPage')).TripPage }) },
          { path: 'group', lazy: async () => ({ Component: (await import('@/pages/group/GroupPage')).GroupPage }) },
          { path: 'budget', lazy: async () => ({ Component: (await import('@/pages/budget/BudgetPage')).BudgetPage }) },
          { path: 'journal', lazy: async () => ({ Component: (await import('@/pages/memories/JournalsPage')).JournalsPage }) },
          { path: 'journal/:id', lazy: async () => ({ Component: (await import('@/pages/memories/JournalPage')).JournalPage }) },
          { path: 'memories', lazy: async () => ({ Component: (await import('@/pages/memories/MemoriesPage')).MemoriesPage }) },
          { path: 'memories/albums/:id', lazy: async () => ({ Component: (await import('@/pages/memories/AlbumPage')).AlbumPage }) },
          { path: 'stats', lazy: async () => ({ Component: (await import('@/pages/stats/StatsPage')).StatsPage }) },
          { path: 'stats/:year', lazy: async () => ({ Component: (await import('@/pages/stats/YearPage')).YearPage }) },
          { path: 'achievements', lazy: async () => ({ Component: (await import('@/pages/stats/AchievementsPage')).AchievementsPage }) },
          { path: 'invitations/:id', lazy: async () => ({ Component: (await import('@/pages/group/InvitationPage')).InvitationPage }) },
          { path: 'planner', lazy: async () => ({ Component: (await import('@/pages/planner/PlannerPage')).PlannerPage }) },
          { path: 'planner/:id', lazy: async () => ({ Component: (await import('@/pages/planner/PlanPage')).PlanPage }) },
          { path: 'profile', lazy: async () => ({ Component: (await import('@/pages/profile/ProfilePage')).ProfilePage }) },
        ],
      },
      { path: '*', lazy: async () => ({ Component: (await import('@/pages/SimplePages')).NotFoundPage }) },
    ],
  },
])
