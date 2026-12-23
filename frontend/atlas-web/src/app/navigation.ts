import {
  Award,
  Bookmark,
  BookOpen,
  ChartColumn,
  Compass,
  Images,
  Landmark,
  Library,
  Luggage,
  Map,
  Newspaper,
  NotebookPen,
  Settings,
  Sparkles,
  UserRound,
  Users,
  UsersRound,
  Wallet,
  type LucideIcon,
} from 'lucide-react'

export type NavItem = {
  label: string
  path: string
  icon: LucideIcon
  /** One sentence shown on the page and in search. Plain language, no marketing. */
  summary: string
  /** Roadmap milestone that delivers this page. `null` means it already works. */
  milestone: string | null
}

export type NavGroup = { label: string; items: NavItem[] }

export const navigation: NavGroup[] = [
  {
    label: 'Explore',
    items: [
      { label: 'Discover', path: '/discover', icon: Compass, milestone: null, summary: 'Ideas for your next trip: what’s in season, what suits your style, and places by continent.' },
      { label: 'Destinations', path: '/destinations', icon: Landmark, milestone: null, summary: 'Search countries, cities and regions by budget, season and activity.' },
      { label: 'Travel guides', path: '/guides', icon: BookOpen, milestone: null, summary: 'Read guides written by travellers who have been there.' },
      { label: 'Interactive map', path: '/map', icon: Map, milestone: null, summary: 'Explore places on a world map and find what is nearby.' },
    ],
  },
  {
    label: 'Your world',
    items: [
      { label: 'My trips', path: '/trips', icon: Luggage, milestone: null, summary: 'Keep every upcoming and past trip, day by day, in one place.' },
      { label: 'Bucket list', path: '/bucket-list', icon: Bookmark, milestone: null, summary: 'Save the places you want to see one day.' },
      { label: 'Travel journal', path: '/journal', icon: NotebookPen, milestone: null, summary: 'Write about your journeys while they are still fresh.' },
      { label: 'Travel memories', path: '/memories', icon: Images, milestone: null, summary: 'Keep your photos and videos organised by trip and place.' },
    ],
  },
  {
    label: 'Plan',
    items: [
      { label: 'AI trip planner', path: '/planner', icon: Sparkles, milestone: null, summary: 'Describe the trip you want and get a day-by-day plan you can edit.' },
      { label: 'Group travel', path: '/group', icon: Users, milestone: null, summary: 'Plan together: invite friends, vote on ideas and edit the plan live.' },
      { label: 'Budget & expenses', path: '/budget', icon: Wallet, milestone: null, summary: 'Set a budget, log spending and settle up fairly with your group.' },
    ],
  },
  {
    label: 'Community',
    items: [
      { label: 'Travel feed', path: '/feed', icon: Newspaper, milestone: null, summary: 'See where the travellers you follow have been.' },
      { label: 'Collections', path: '/collections', icon: Library, milestone: null, summary: 'Group places, guides and itineraries into lists you can share.' },
      { label: 'Travellers', path: '/travellers', icon: UsersRound, milestone: null, summary: 'Find people with similar travel interests.' },
    ],
  },
  {
    label: 'Personal',
    items: [
      { label: 'Travel statistics', path: '/stats', icon: ChartColumn, milestone: 'M12', summary: 'Countries, cities and distance travelled, counted from your trips.' },
      { label: 'Achievements', path: '/achievements', icon: Award, milestone: 'M12', summary: 'Milestones you reach as you travel.' },
      { label: 'Profile', path: '/profile', icon: UserRound, milestone: null, summary: 'Your travel profile, photo and who can see them.' },
      { label: 'Settings', path: '/settings', icon: Settings, milestone: null, summary: 'Appearance, travel preferences, password and your data.' },
    ],
  },
]

export const allNavItems = navigation.flatMap((g) => g.items)

/** Groups whose pages hold a person's own data and so need an account. */
const accountGroups = new Set(['Your world', 'Plan', 'Personal'])

/** Paths that need a signed-in account. Settings stays open: appearance works for guests. The list of travellers is not for guests. */
export const accountPaths = new Set(
  [...navigation.filter((g) => accountGroups.has(g.label)).flatMap((g) => g.items.map((i) => i.path)).filter((p) => p !== '/settings'), '/travellers'],
)

/** Shown in the mobile bottom bar: the five most-used destinations. */
export const mobilePrimary = ['/discover', '/trips', '/planner', '/feed', '/profile']

export const milestoneNames: Record<string, string> = {
  M3: 'Destination discovery',
  M4: 'Interactive map',
  M5: 'My trips',
  M6: 'AI trip planner',
  M8: 'Budget and expenses',
  M9: 'Journal and media',
  M10: 'Community',
  M11: 'Travel intelligence',
  M12: 'Statistics and achievements',
}
