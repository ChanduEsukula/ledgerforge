import { motion, useTransform, type MotionValue } from 'motion/react'

// The same cubic corridor as the stage. Every strand and particle stays on its curvature.
function position(t: number, lane = 0) {
  const v = Math.max(0, Math.min(1, t))
  const u = 1 - v
  return { x: u*u*u*120 + 3*u*u*v*270 + 3*u*v*v*530 + v*v*v*680,
    y: u*u*u*150 + 3*u*u*v*35 + 3*u*v*v*35 + v*v*v*150 + lane }
}
const colors = ['#67e8f9', '#38bdf8', '#818cf8']

function Strand({ progress, lane, color, glow = false, filterId }: {
  progress: MotionValue<number>; lane: number; color: string; glow?: boolean; filterId: string
}) {
  const d = useTransform(progress, head => Array.from({ length: 14 }, (_, index) => {
    const distance = (13-index)/13
    const t = Math.max(0, head - distance*.26)
    const p = position(t, Math.sin(distance*Math.PI)*lane + Math.sin(t*24 + lane)*distance*1.5)
    return `${index ? 'L' : 'M'}${p.x.toFixed(2)} ${p.y.toFixed(2)}`
  }).join(' '))
  const gradientId = `${filterId}-strand-${lane}-${glow ? 'glow' : 'fine'}`
  return <>
    <defs><linearGradient id={gradientId}>
      <stop stopColor={color} stopOpacity="0"/><stop offset=".55" stopColor={color} stopOpacity=".6"/>
      <stop offset="1" stopColor={color}/>
    </linearGradient></defs>
    <motion.path d={d} stroke={`url(#${gradientId})`} strokeWidth={glow ? 9 : 1.15}
      opacity={glow ? .18 : .8} strokeLinecap="round" filter={glow ? `url(#${filterId})` : undefined} />
  </>
}

function Particle({ progress, index }: { progress: MotionValue<number>; index: number }) {
  const distance = (index + 1) / 25
  const lane = ((index % 3)-1)*5
  const coordinates = (head: number) => position(head - distance*.27,
    Math.sin(distance*Math.PI)*lane + Math.sin(head*17 + index)*1.5)
  const cx = useTransform(progress, head => coordinates(head).x)
  const cy = useTransform(progress, head => coordinates(head).y)
  const opacity = useTransform(progress, head => head < distance*.27 ? 0 : .85*(1-distance)**.7)
  return <motion.circle cx={cx} cy={cy} r={1.1 + (index%4)*.4} fill={colors[index%3]} opacity={opacity}/>
}

/** Bounded SVG geometry driven by one motion value; no canvas, custom frame loop or React frame updates. */
export function ValueStream({ progress, id, submitting, confirmed, uncertain, still }: {
  progress: MotionValue<number>; id: string; submitting: boolean; confirmed: boolean; uncertain: boolean; still: boolean
}) {
  const cx = useTransform(progress, head => position(head).x)
  const cy = useTransform(progress, head => position(head).y)
  // Pending streams dissolve before the destination and re-form at the origin, never imply arrival.
  const opacity = useTransform(progress, head => submitting && !still
    ? Math.max(0, Math.min(1, head/.045, (.68-head)/.07)) : 1)
  return <motion.g opacity={opacity} data-value-stream="true">
    <defs>
      <filter id={`${id}-stream-glow`} x="-30%" y="-150%" width="160%" height="400%">
        <feGaussianBlur stdDeviation="3"/>
      </filter>
      <radialGradient id={`${id}-pulse-glow`}>
        <stop stopColor={uncertain ? '#fcd34d' : '#a5f3fc'} stopOpacity=".7"/>
        <stop offset="1" stopColor="#38bdf8" stopOpacity="0"/>
      </radialGradient>
    </defs>
    <motion.g initial={false} animate={{ opacity: confirmed ? .2 : 1 }}
      transition={{ delay: still ? 0 : .7, duration: still ? 0 : .35 }}>
      <Strand progress={progress} lane={0} color="#38bdf8" glow filterId={`${id}-stream-glow`}/>
      {[-6, 0, 6].map((lane, i) => <Strand key={lane} progress={progress} lane={lane} color={colors[i]} filterId={`${id}-stream-glow`}/>)}
      {Array.from({ length: 24 }, (_, index) => <Particle key={index} index={index} progress={progress}/>)}
      <motion.ellipse cx={cx} cy={cy} rx="21" ry="12" fill={`url(#${id}-pulse-glow)`}/>
      <motion.circle cx={cx} cy={cy} r="3.2" fill={uncertain ? '#fde68a' : '#e0faff'}/>
    </motion.g>
  </motion.g>
}
