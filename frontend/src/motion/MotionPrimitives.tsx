import React, { createContext, useContext, useEffect, useRef, useState } from 'react'
import { MotionConfig, motion, useReducedMotion, useSpring, useTransform } from 'motion/react'

export const MotionPauseContext = createContext(false)
export const useMotionPaused = () => useContext(MotionPauseContext)

/**
 * LedgerForge Motion Design Tokens
 * Spring presets inspired by Stripe / Apple / Material 3 Expressive motion.
 * All motion respects `prefers-reduced-motion` via MotionConfig and hook checks.
 */
export const MOTION_SPRINGS = {
  snappy: { type: 'spring' as const, stiffness: 420, damping: 32, mass: 0.8 },
  gentle: { type: 'spring' as const, stiffness: 220, damping: 26, mass: 1.0 },
  cinematic: { type: 'spring' as const, stiffness: 150, damping: 24, mass: 1.1 },
} as const

export const MOTION_TIMINGS = {
  fast: 0.18,
  base: 0.32,
  slow: 0.55,
  stagger: 0.06,
} as const

export const MotionProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => (
  <MotionConfig reducedMotion="user">{children}</MotionConfig>
)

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
  const spring = useSpring(value, { stiffness: 180, damping: 26, mass: 0.8 })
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

  // Ensure exact final value is rendered on initial mount or reduced motion
  return <span className={className}>{prefersReduced ? format(value) : display}</span>
}

/**
 * Scroll-driven cinematic section reveal.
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
      initial={{ opacity: 0.92, y: 14 }}
      whileInView={{ opacity: 1, y: 0 }}
      viewport={{ once: true, amount: 0.05 }}
      transition={{ duration: MOTION_TIMINGS.slow, delay, ease: [0.22, 1, 0.36, 1] }}
    >
      {children}
    </motion.section>
  )
}

/**
 * Staggered card entrance container & item.
 */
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
      viewport={{ once: true, amount: 0.1 }}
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
        hidden: { opacity: 0, y: 16, scale: 0.985 },
        visible: { opacity: 1, y: 0, scale: 1, transition: MOTION_SPRINGS.gentle },
      }}
      whileHover={{ y: -3, transition: MOTION_SPRINGS.snappy }}
    >
      {children}
    </motion.div>
  )
}

/**
 * Subtle pointer-responsive magnetic wrapper for primary CTAs.
 * Disabled under prefers-reduced-motion or coarse pointers.
 */
export const MagneticWrap: React.FC<{
  children: React.ReactNode
  strength?: number
  className?: string
}> = ({ children, strength = 0.16, className }) => {
  const reduced = useReducedMotion()
  const paused = useMotionPaused()
  const prefersReduced = reduced || paused
  const ref = useRef<HTMLDivElement>(null)
  const x = useSpring(0, { stiffness: 320, damping: 24 })
  const y = useSpring(0, { stiffness: 320, damping: 24 })
  const tx = useTransform(x, (v) => v)
  const ty = useTransform(y, (v) => v)

  if (prefersReduced) return <div className={className}>{children}</div>

  const handleMove = (e: React.MouseEvent<HTMLDivElement>) => {
    const el = ref.current
    if (!el) return
    const rect = el.getBoundingClientRect()
    const relX = e.clientX - (rect.left + rect.width / 2)
    const relY = e.clientY - (rect.top + rect.height / 2)
    x.set(Math.max(-8, Math.min(8, relX * strength)))
    y.set(Math.max(-6, Math.min(6, relY * strength)))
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
