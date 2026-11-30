import { useCallback, useEffect, lazy, Suspense, useState, useSyncExternalStore } from "react"
import { bankingApi } from "./services/bankingApi"
import { MotionProvider } from "./motion/MotionPrimitives"
import type { Page } from "./components/ui/Primitives"
import { HomePage } from "./pages/home/HomePage"
import { navigateTo, useLocation } from "./services/navigation"
const DashboardPage = lazy(() => import("./pages/dashboard/DashboardPage").then(m => ({ default: m.DashboardPage })))
import { ArchitecturePage } from "./pages/architecture/ArchitecturePage"
import { FaqPage } from "./pages/faq/FaqPage"
import "./design/tokens.css"
import "./Landing.css"

export default function App() {
  const route = useLocation()
  const [demoActivated, setDemoActivated] = useState(false)
  const expiresAt = useSyncExternalStore(bankingApi.subscribe, bankingApi.getExpiry)
  const page = route.page === "dashboard" && !demoActivated && expiresAt === null ? "home" : route.page
  const [now, setNow] = useState(Date.now())

  useEffect(() => {
    const interval = window.setInterval(() => setNow(Date.now()), 1000)
    return () => window.clearInterval(interval)
  }, [])

  const seconds =
    expiresAt === null
      ? 15 * 60
      : Math.max(0, Math.ceil((expiresAt - Math.max(now, Date.now())) / 1000))

  useEffect(() => {
    if (seconds === 0) bankingApi.expire()
  }, [seconds])

  const navigate = useCallback((destination: Page) => {
    if (destination === "dashboard") setDemoActivated(true)
    navigateTo(destination, destination === "dashboard" && route.page === "dashboard" ? route.view : "overview")
  }, [route.page, route.view])

  return (
    <MotionProvider>
      <Suspense fallback={<main role="status" style={{ minHeight: "70vh", display: "grid", placeItems: "center" }}>Opening workspace…</main>}>
      {page === "home" ? (
        <HomePage navigate={navigate} />
      ) : page === "dashboard" ? (
        <DashboardPage navigate={navigate} seconds={seconds} />
      ) : page === "faq" ? (
        <FaqPage navigate={navigate} />
      ) : (
        <ArchitecturePage navigate={navigate} />
      )}
      </Suspense>
    </MotionProvider>
  )
}
