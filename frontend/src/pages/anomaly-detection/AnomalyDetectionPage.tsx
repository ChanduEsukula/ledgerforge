import React from 'react'
import { AnomalyDetectionDashboard } from '../../components/AnomalyDetectionDashboard'
import styles from './AnomalyDetectionPage.module.css'

export const AnomalyDetectionPage: React.FC<{ onInspectTransaction?: (id: string) => void }> = (props) => (
  <section className={styles.pageContainer} aria-label="Anomaly Detection workspace">
    <AnomalyDetectionDashboard {...props} />
  </section>
)
