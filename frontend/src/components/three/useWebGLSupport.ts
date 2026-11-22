import { useEffect, useRef, useState } from 'react'
import { useMotionPaused } from '../../motion/MotionPrimitives'

/**
 * Safely detects WebGL support, prefers-reduced-motion, and element viewport visibility.
 * Ensures 3D scenes pause when off-screen and gracefully fall back when WebGL is unavailable.
 */
export function useWebGLSupport() {
  const paused = useMotionPaused()
  const [webglAvailable, setWebglAvailable] = useState<boolean>(() => {
    if (typeof window === 'undefined') return false
    try {
      const canvas = document.createElement('canvas')
      const gl = canvas.getContext('webgl2') || canvas.getContext('webgl')
      const supported = Boolean(gl)
      gl?.getExtension('WEBGL_lose_context')?.loseContext()
      return supported
    } catch {
      return false
    }
  })

  const [prefersReducedMotion, setPrefersReducedMotion] = useState<boolean>(() => {
    if (typeof window === 'undefined' || !window.matchMedia) return false
    return window.matchMedia('(prefers-reduced-motion: reduce)').matches
  })

  useEffect(() => {
    if (typeof window === 'undefined' || !window.matchMedia) return
    const mq = window.matchMedia('(prefers-reduced-motion: reduce)')
    const onChange = (e: MediaQueryListEvent) => setPrefersReducedMotion(e.matches)
    mq.addEventListener('change', onChange)
    return () => mq.removeEventListener('change', onChange)
  }, [])

  // Handle WebGL context loss defensively
  const markUnavailable = () => setWebglAvailable(false)

  return { webglAvailable, prefersReducedMotion: prefersReducedMotion || paused, markUnavailable }
}

export function useInViewport<T extends HTMLElement>() {
  const ref = useRef<T | null>(null)
  const [inView, setInView] = useState<boolean>(true)

  useEffect(() => {
    const el = ref.current
    if (!el || typeof IntersectionObserver === 'undefined') return
    const observer = new IntersectionObserver(
      (entries) => {
        setInView(entries[0]?.isIntersecting ?? true)
      },
      { threshold: 0.05 }
    )
    observer.observe(el)
    return () => observer.disconnect()
  }, [])

  return { ref, inView }
}
