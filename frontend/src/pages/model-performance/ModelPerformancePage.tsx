import React from 'react'
import { ModelPerformanceDashboard } from '../../components/ModelPerformanceDashboard'
import styles from './ModelPerformancePage.module.css'

export const ModelPerformancePage: React.FC = () => (
  <section className={styles.pageContainer} aria-label="Model Performance workspace">
    <ModelPerformanceDashboard />
  </section>
)
