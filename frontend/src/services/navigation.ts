import { useSyncExternalStore } from 'react'
import type { DashboardView, Page } from '../components/ui/Primitives'
const views: DashboardView[] = ['overview','accounts','transfer','history','spending','risk','assistant','fraud-intel','anomaly-detection','model-perf','reliability','failure-lab']
const positions = new Map<string, number>()
function subscribe(listener: () => void) {
  let previousHash = location.hash
  const changed = () => {
    const next = location.hash
    if (next !== previousHash) {
      positions.set(previousHash, window.scrollY)
      previousHash = next
      listener()
      requestAnimationFrame(() => window.scrollTo(0, positions.get(next) ?? 0))
    } else listener() // popstate + hashchange can describe the same navigation.
  }
  window.addEventListener('popstate', changed); window.addEventListener('hashchange', changed); window.addEventListener('ledgerforge:navigation', changed)
  return () => { window.removeEventListener('popstate', changed); window.removeEventListener('hashchange', changed); window.removeEventListener('ledgerforge:navigation', changed) }
}
export function readLocation(hash = window.location.hash): { page: Page; view: DashboardView } {
  const [page, view] = hash.replace(/^#\/?/, '').split('/')
  return { page: page === 'dashboard' || page === 'faq' || page === 'architecture' ? page : 'home', view: views.includes(view as DashboardView) ? view as DashboardView : 'overview' }
}
export function useLocation() { return readLocation(useSyncExternalStore(subscribe, () => window.location.hash, () => '')) }
export function navigateTo(page: Page, view: DashboardView = 'overview') {
  positions.set(location.hash, window.scrollY)
  const hash = page === 'home' ? '#/home' : page === 'dashboard' ? `#/dashboard/${view}` : `#/${page}`
  if (location.hash !== hash) { positions.set(hash, 0); window.history.pushState(null, '', hash) }
  window.dispatchEvent(new Event('ledgerforge:navigation'))
}
