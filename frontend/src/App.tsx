import { useCallback, useEffect, useState, useSyncExternalStore } from "react"
import { bankingApi } from "./services/bankingApi"
import { MotionProvider } from "./motion/MotionPrimitives"
import type { Page } from "./components/ui/Primitives"
import { HomePage } from "./pages/home/HomePage"
import { DashboardPage } from "./pages/dashboard/DashboardPage"
import { ArchitecturePage } from "./pages/architecture/ArchitecturePage"
import { FaqPage } from "./pages/faq/FaqPage"
import "./design/tokens.css"
import "./Landing.css"

export default function App() {
  const [page, setPage] = useState<Page>("home")
  const expiresAt = useSyncExternalStore(bankingApi.subscribe, bankingApi.getExpiry)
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
    setPage(destination)
    window.scrollTo({ top: 0, behavior: "smooth" })
  }, [])

  return (
    <MotionProvider>
      {page === "home" ? (
        <HomePage navigate={navigate} />
      ) : page === "dashboard" ? (
        <DashboardPage navigate={navigate} seconds={seconds} />
      ) : page === "faq" ? (
        <FaqPage navigate={navigate} />
      ) : (
        <ArchitecturePage navigate={navigate} />
      )}
    </MotionProvider>
  )
}
