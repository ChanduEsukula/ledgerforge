import React, { createContext, useContext, useEffect, useRef, useState } from 'react'
import { MotionConfig, motion, useReducedMotion, useSpring, useTransform } from 'motion/react'

export const MotionPauseContext = createContext(false)
export const useMotionPaused = () => useContext(MotionPauseContext)

/**
 * LedgerForge Motion Design System (2027–2028)
 * - Small interactions: 120–220ms
 * - Page transitions: 220–360ms
 * - Contextual reveals: 400–520ms
 * Strictly respects `prefers-reduced-motion` and user pause control.
 */
export const MOTION_SPRINGS = {
  snappy: { type: 'spring' as const, stiffness: 460, damping: 36, mass: 0.75 },
  gentle: { type: 'spring' as const, stiffness: 260, damping: 30, mass: 0.95 },
  cinematic: { type: 'spring' as const, stiffness: 180, damping: 28, mass: 1.05 },
} as const

export const MOTION_TIMINGS = {
  fast: 0.16,
  base: 0.28,
  slow: 0.46,
  stagger: 0.05,
} as const

export const MOTION_EASE = [0.22, 1, 0.36, 1] as const

export const MotionProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => (
  <MotionConfig reducedMotion="user">{children}</MotionConfig>
)

/**
 * Seamless, understated view transition wrapper (220–300ms).
 * Instant under prefers-reduced-motion or paused motion.
 */
export const PageTransition: React.FC<{
  viewKey: string
  children: React.ReactNode
  className?: string
}> = ({ viewKey, children, className }) => {
  const reduced = useReducedMotion()
  const paused = useMotionPaused()
  if (reduced || paused) {
    return <div className={className}>{children}</div>
  }
  return (
    <motion.div
      key={viewKey}
      className={className}
      initial={{ opacity: 0.01, y: 8 }}
      animate={{ opacity: 1, y: 0 }}
      transition={{ duration: MOTION_TIMINGS.base, ease: MOTION_EASE }}
    >
      {children}
    </motion.div>
  )
}

/**
 * Smoothly animates numerical transitions (e.g., account balances, KPIs)
 * using real backend-returned values. Instant under reduced motion.
 */
export const AnimatedNumber: React.FC<{
  value: number
  format?: (val: number) => string
  className?: string
}> = ({ value, format = (v) => v.toFixed(2), className }) => {
  const reduced = useReducedMotion()
  const paused = useMotionPaused()
  const prefersReduced = reduced || paused
  const spring = useSpring(value, { stiffness: 210, damping: 28, mass: 0.8 })
  const [display, setDisplay] = useState<string>(() => format(value))

  useEffect(() => {
    if (prefersReduced) {
      setDisplay(format(value))
      return
    }
    spring.set(value)
  }, [value, prefersReduced, spring, format])

  useEffect(() => {
    if (prefersReduced) return
    const unsub = spring.on('change', (latest) => {
      setDisplay(format(latest))
    })
    return () => unsub()
  }, [spring, format, prefersReduced])

  return <span className={className}>{prefersReduced ? format(value) : display}</span>
}

/**
 * Scroll-driven editorial section reveal.
 */
export const RevealSection: React.FC<{
  children: React.ReactNode
  className?: string
  delay?: number
  id?: string
  tabIndex?: number
  'aria-labelledby'?: string
}> = ({ children, className, delay = 0, id, tabIndex, 'aria-labelledby': ariaLabelledBy }) => {
  const reduced = useReducedMotion()
  const paused = useMotionPaused()
  const prefersReduced = reduced || paused

  if (prefersReduced) {
    return (
      <section id={id} tabIndex={tabIndex} aria-labelledby={ariaLabelledBy} className={className}>
        {children}
      </section>
    )
  }

  return (
    <motion.section
      id={id}
      tabIndex={tabIndex}
      aria-labelledby={ariaLabelledBy}
      className={className}
      initial={{ opacity: 0.94, y: 12 }}
      whileInView={{ opacity: 1, y: 0 }}
      viewport={{ once: true, amount: 0.05 }}
      transition={{ duration: MOTION_TIMINGS.slow, delay, ease: MOTION_EASE }}
    >
      {children}
    </motion.section>
  )
}

export const StaggerGrid: React.FC<{
  children: React.ReactNode
  className?: string
}> = ({ children, className }) => {
  const reduced = useReducedMotion()
  const paused = useMotionPaused()
  const prefersReduced = reduced || paused
  if (prefersReduced) return <div className={className}>{children}</div>

  return (
    <motion.div
      className={className}
      initial="hidden"
      whileInView="visible"
      viewport={{ once: true, amount: 0.08 }}
      variants={{
        hidden: {},
        visible: { transition: { staggerChildren: MOTION_TIMINGS.stagger } },
      }}
    >
      {children}
    </motion.div>
  )
}

export const StaggerCard: React.FC<{
  children: React.ReactNode
  className?: string
  onClick?: () => void
}> = ({ children, className, onClick }) => {
  const reduced = useReducedMotion()
  const paused = useMotionPaused()
  const prefersReduced = reduced || paused
  if (prefersReduced) {
    return (
      <div className={className} onClick={onClick}>
        {children}
      </div>
    )
  }

  return (
    <motion.div
      className={className}
      onClick={onClick}
      variants={{
        hidden: { opacity: 0, y: 10 },
        visible: { opacity: 1, y: 0, transition: MOTION_SPRINGS.gentle },
      }}
      whileHover={{ y: -2, transition: MOTION_SPRINGS.snappy }}
    >
      {children}
    </motion.div>
  )
}

/**
 * Restrained pointer-responsive magnetic wrapper for primary CTAs.
 */
export const MagneticWrap: React.FC<{
  children: React.ReactNode
  strength?: number
  className?: string
}> = ({ children, strength = 0.12, className }) => {
  const reduced = useReducedMotion()
  const paused = useMotionPaused()
  const prefersReduced = reduced || paused
  const ref = useRef<HTMLDivElement>(null)
  const x = useSpring(0, { stiffness: 360, damping: 28 })
  const y = useSpring(0, { stiffness: 360, damping: 28 })
  const tx = useTransform(x, (v) => v)
  const ty = useTransform(y, (v) => v)

  if (prefersReduced) return <div className={className}>{children}</div>

  const handleMove = (e: React.MouseEvent<HTMLDivElement>) => {
    const el = ref.current
    if (!el) return
    const rect = el.getBoundingClientRect()
    const relX = e.clientX - (rect.left + rect.width / 2)
    const relY = e.clientY - (rect.top + rect.height / 2)
    x.set(Math.max(-6, Math.min(6, relX * strength)))
    y.set(Math.max(-4, Math.min(4, relY * strength)))
  }

  const handleLeave = () => {
    x.set(0)
    y.set(0)
  }

  return (
    <motion.div
      ref={ref}
      className={className}
      style={{ x: tx, y: ty, display: 'inline-flex' }}
      onMouseMove={handleMove}
      onMouseLeave={handleLeave}
    >
      {children}
    </motion.div>
  )
}
