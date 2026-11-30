import { useEffect, useId } from 'react'
import { animate, motion, useMotionValue, useReducedMotion } from 'motion/react'
import { Icon, formatCurrencyUsd } from '../ui/Primitives'
import { useInViewport } from '../three/useWebGLSupport'
import styles from './EnergyRibbonTransfer.module.css'
import { ValueStream } from './ValueStream'

export type TransferRibbonState = 'idle' | 'submitting' | 'uncertain' | 'completed' | 'rejected' | 'unavailable_risk'
export interface EnergyRibbonTransferProps {
  sourceName: string; destinationName: string; amountFormatted: string; state: TransferRibbonState
  statusMessage?: string; receiptId?: string; sourceBalance?: number; destinationBalance?: number; paused?: boolean
}
const rail = 'M120 150 C270 35 530 35 680 150'
const point = (t: number, a: number, b: number, c: number, d: number) => (1-t)**3*a + 3*(1-t)**2*t*b + 3*(1-t)*t*t*c + t**3*d

/** SVG corridor: pending motion stays inside the rail. Only a confirmed API state can reach the destination. */
export function EnergyRibbonTransfer(p: EnergyRibbonTransferProps) {
  const reduced = useReducedMotion()
  const { ref, inView } = useInViewport<HTMLDivElement>()
  const id = useId().replace(/:/g, '')
  const progress = useMotionValue(0)
  const confirmed = p.state === 'completed' || p.state === 'unavailable_risk'
  const submitting = p.state === 'submitting'
  const uncertain = p.state === 'uncertain'
  const still = reduced || p.paused || !inView
  const status = p.state === 'submitting' ? 'Submitting to ledger…' : uncertain ? 'Checking payment status…'
    : p.state === 'unavailable_risk' ? 'Payment completed · Advisory unavailable' : confirmed ? 'Server-confirmed commit'
    : p.state === 'rejected' ? 'Request rejected · No confirmed transfer' : 'Ready to submit'

  useEffect(() => {
    if (still) { progress.set(confirmed ? 1 : submitting || uncertain ? .45 : 0); return }
    if (submitting) {
      const control = animate(progress, [0, .68, .68], { duration: 2.1, times: [0, .9, 1], repeat: Infinity, ease: 'easeInOut' })
      return () => control.stop()
    }
    if (confirmed) {
      const control = animate(progress, 1, { duration: .65, ease: [.22,1,.36,1] })
      return () => control.stop()
    }
    if (p.state === 'idle') progress.set(0)
  }, [p.state, confirmed, submitting, uncertain, still, progress])

  return (
    <div ref={ref} className={`payment-graphic ${styles.stage}`} data-state={p.state} data-static={still ? 'true' : 'false'} role="region" aria-label="Payment transfer flow visualizer">
      <div className={styles.stageHeader}><span>LEDGERFORGE / VALUE CORRIDOR</span><span className={styles.stateTag}>{confirmed ? 'CONFIRMED' : uncertain ? 'UNRESOLVED' : submitting ? 'AWAITING API' : p.state === 'rejected' ? 'NOT CONFIRMED' : 'PREVIEW'}</span></div>
      <div className={styles.value}><strong>{p.amountFormatted.replace(/ USD$/, '')}</strong><span>FICTIONAL USD</span></div>
      <div className={styles.scene} aria-hidden="true">
        <svg className={styles.corridor} viewBox="0 0 800 260" fill="none" preserveAspectRatio="xMidYMid meet">
          <defs>
            <linearGradient id={`${id}-rail`}><stop stopColor="#38bdf8"/><stop offset=".55" stopColor="#a78bfa"/><stop offset="1" stopColor={confirmed ? '#6ee7b7' : '#818cf8'}/></linearGradient>
          </defs>
          <ellipse cx="400" cy="218" rx="265" ry="23" fill="#7c3aed" opacity=".06"/>
          <path d={rail} stroke={`url(#${id}-rail)`} strokeWidth="18" opacity=".09"/>
          <path d={rail} stroke={`url(#${id}-rail)`} strokeWidth="4" opacity=".65"/>
          <path d="M120 166 C270 51 530 51 680 166" stroke="#818cf8" strokeWidth="1" opacity=".23"/>
          {[.12,.28,.44,.60,.76,.90].map(t => <circle key={t} cx={point(t,120,270,530,680)} cy={point(t,150,35,35,150)} r="3" fill="#c4b5fd" opacity=".6"/>)}
          {(submitting || uncertain || confirmed) && <ValueStream progress={progress} id={id}
            submitting={submitting} confirmed={confirmed} uncertain={uncertain} still={Boolean(still)}/>}
          {confirmed && <motion.g initial={still ? false : { opacity:0 }} animate={{opacity:1}} transition={{delay:still ? 0 : .6}}>
            <motion.circle cx="680" cy="150" stroke="#6ee7b7" strokeWidth="2" initial={still ? false : { r:15, opacity:.9 }} animate={still ? { r:30, opacity:.25 } : { r:[15,48], opacity:[.65,0] }} transition={{delay:still ? 0 : .6, duration:still ? 0 : .5}}/>
            <circle cx="680" cy="150" r="30" stroke="#6ee7b7" opacity=".3"/>
          </motion.g>}
        </svg>
        <div className={styles.accountNodes}>
          <div className={styles.accountNode}><Icon name="wallet" size={20}/><small>SOURCE ACCOUNT</small><b>{p.sourceName}</b>{p.sourceBalance !== undefined && <span>{formatCurrencyUsd(p.sourceBalance)}</span>}<i>DEBIT ORIGIN</i></div>
          <div className={`${styles.accountNode} ${confirmed ? styles.arrived : ''}`}><Icon name={confirmed ? 'check' : 'wallet'} size={20}/><small>DESTINATION</small><b>{p.destinationName}</b>{p.destinationBalance !== undefined && <span>{formatCurrencyUsd(p.destinationBalance)}</span>}<i>{confirmed ? 'ARRIVAL CONFIRMED' : 'CREDIT DESTINATION'}</i></div>
        </div>
      </div>
      <div className={styles.status} role="status"><Icon name={confirmed ? 'check' : p.state === 'rejected' || uncertain ? 'warning' : 'shield'} size={16}/>{status}</div>
      {(submitting || uncertain) && <div className={styles.progress} role="progressbar" aria-label={status}><span/>{uncertain ? 'Outcome unknown. Retry the same action with its retained request key.' : 'Awaiting server confirmation. No balance is credited by this animation.'}</div>}
      {p.state === 'rejected' && <p className={styles.guidance}>{p.statusMessage || 'Review the request before submitting again.'}</p>}
      {confirmed && <div className={styles.receipt}>
        <div className={styles.postings}><span>DEBIT −{p.amountFormatted}</span><Icon name="layers" size={18}/><span>CREDIT +{p.amountFormatted}</span></div>
        <p>Balanced double-entry contract · server-confirmed transfer</p>
        {p.receiptId && <p className={styles.reference}>Transaction reference <code>{p.receiptId}</code></p>}
        <small>Journal signals illustrate the posting contract; inspect the transaction for returned statement evidence.</small>
      </div>}
    </div>
  )
}
