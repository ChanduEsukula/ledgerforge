import React from 'react'
import { ReliabilityCenterDashboard } from '../../components/ReliabilityCenterDashboard'
import styles from './ReliabilityCenterPage.module.css'

export const ReliabilityCenterPage: React.FC = () => (
  <section className={styles.pageContainer} aria-label="Reliability Center workspace">
    <ReliabilityCenterDashboard />
  </section>
)
