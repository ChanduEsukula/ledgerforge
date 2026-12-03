import React, { useState, useEffect, useMemo } from 'react'
import { bankingApi, type MlEvaluationArtifacts, type SupervisedModelMetricArtifact } from '../services/bankingApi'
import { EChartWrapper } from './EChartWrapper'

export const ModelPerformanceDashboard: React.FC = () => {
  const [artifacts, setArtifacts] = useState<MlEvaluationArtifacts | null>(null)
  const [artifactSource, setArtifactSource] = useState<'live' | 'fallback'>('fallback')
  const [selectedKey, setSelectedKey] = useState<string>('hist_gradient_boosting')

  useEffect(() => {
    let isMounted = true
    bankingApi.getMlEvaluationArtifactsWithSource().then(({ artifacts: data, source }) => {
      if (isMounted) {
        setArtifacts(data)
        setArtifactSource(source)
      }
    })
    return () => {
      isMounted = false
    }
  }, [])

  const supervisedList = artifacts?.supervisedModels || []
  const currentModel: SupervisedModelMetricArtifact | undefined =
    supervisedList.find((m) => m.key === selectedKey) || supervisedList[0]

  const calibrationChartOption = useMemo(() => {
    const names = supervisedList.map((m) => m.name.split('(')[0].trim())
    return {
      tooltip: { trigger: 'axis', backgroundColor: '#0f172a', borderColor: '#8b5cf6', textStyle: { color: '#f8fafc' } },
      legend: { data: ['Brier Score (lower is better)', 'ECE (lower is better)'], textStyle: { color: '#cbd5e1' }, top: 0 },
      grid: { left: 48, right: 16, top: 36, bottom: 32 },
      xAxis: {
        type: 'category',
        data: names,
        axisLabel: { color: '#94a3b8', fontSize: 11 },
        axisLine: { lineStyle: { color: 'rgba(148,163,184,0.25)' } },
      },
      yAxis: {
        type: 'value',
        axisLabel: { color: '#94a3b8', fontSize: 11 },
        splitLine: { lineStyle: { color: 'rgba(148,163,184,0.12)' } },
      },
      series: [
        { name: 'Brier Score (lower is better)', type: 'bar', data: supervisedList.map((m) => m.brierScore), itemStyle: { color: '#2dd4a3', borderRadius: [5, 5, 0, 0] } },
        { name: 'ECE (lower is better)', type: 'bar', data: supervisedList.map((m) => m.ece), itemStyle: { color: '#cbd5e1', borderRadius: [5, 5, 0, 0] } },
      ],
    }
  }, [supervisedList])

  if (!currentModel) {
    return (
      <div className="intelligence-dashboard">
        <div className="dashboard-section-header">
          <h2>Loading evaluation artifacts...</h2>
        </div>
      </div>
    )
  }

  const sha256 = artifacts?.metadata.artifactsSha256[`${currentModel.key}.joblib`] ?? 'N/A'
  const totalTestSamples = currentModel.sampleCount

  return (
    <div className="intelligence-dashboard">
      <div className="dashboard-section-header">
        <div>
          <h2>Model Performance &amp; Evaluation Artifacts</h2>
          <p>
            Transparent empirical metrics on chronological held-out test splits. Confusion matrices, aggregate PR/ROC-AUC and calibration. Raw curve coordinates are not included in this artifact.
          </p>
        </div>
        <div className="section-badge-cluster">
          <span className="badge badge--advisory">
            {artifactSource === 'live' ? 'Live ML Service Artifacts' : 'Bundled Offline Artifact Fallback'}
          </span>
          <span className="badge badge--model">Fixed Seed (42) · Chronological Split</span>
          <span className="badge badge--active">Test Split: N={totalTestSamples}</span>
        </div>
      </div>

      {/* Model Selector Tabs */}
      <div className="model-tabs-bar">
        {supervisedList.map((model) => (
          <button
            key={model.key}
            className={`model-tab-btn ${selectedKey === model.key ? 'active' : ''}`}
            onClick={() => setSelectedKey(model.key)}
          >
            {model.name.split('(')[0].trim()}
            {model.isPrimary && <span className="ml-1.5 text-xs text-cyan-300">★</span>}
          </button>
        ))}
      </div>

      {/* Primary KPI Row */}
      <div className="intelligence-grid-4">
        <div className="glass-card stat-card">
          <span className="stat-label">PR-AUC (Precision-Recall AUC)</span>
          <span className="stat-value">{currentModel.prAuc.toFixed(3)}</span>
          <span className="stat-hint">Primary metric for class-imbalanced fraud</span>
        </div>
        <div className="glass-card stat-card">
          <span className="stat-label">ROC-AUC</span>
          <span className="stat-value">{currentModel.rocAuc !== null ? currentModel.rocAuc.toFixed(3) : 'N/A'}</span>
          <span className="stat-hint">Overall discrimination ability</span>
        </div>
        <div className="glass-card stat-card">
          <span className="stat-label">F1 Score (at threshold {currentModel.threshold.toFixed(2)})</span>
          <span className="stat-value">{currentModel.f1Score.toFixed(3)}</span>
          <span className="stat-hint">Harmonic mean of Precision &amp; Recall</span>
        </div>
        <div className="glass-card stat-card">
          <span className="stat-label">Inference Latency</span>
          <span className="stat-value">{currentModel.latencyMs.toFixed(2)} ms</span>
          <span className="stat-hint">Single CPU thread per 1,000 predictions</span>
        </div>
      </div>

      <div className="intelligence-split-layout">
        {/* Left: Confusion Matrix & Detailed Metrics */}
        <div className="glass-card panel-card">
          <div className="panel-header">
            <div>
              <h3>Confusion Matrix (Held-out Test Partition: N={totalTestSamples.toLocaleString()})</h3>
              <span className="panel-sub">{currentModel.algorithm}</span>
            </div>
            <span className="pill-badge pill-badge--primary">Artifact SHA: {sha256.substring(0, 10)}...</span>
          </div>

          <div className="confusion-matrix-grid">
            <div className="cm-cell cm-cell--tn">
              <span className="cm-label">True Negatives (TN)</span>
              <span className="cm-value">{currentModel.confusionMatrix.tn.toLocaleString()}</span>
              <small>Legitimate transactions classified as legitimate</small>
            </div>
            <div className="cm-cell cm-cell--fp">
              <span className="cm-label">False Positives (FP)</span>
              <span className="cm-value">{currentModel.confusionMatrix.fp.toLocaleString()}</span>
              <small>Legitimate transactions flagged as risk (FPR: {(currentModel.falsePositiveRate * 100).toFixed(2)}%)</small>
            </div>
            <div className="cm-cell cm-cell--fn">
              <span className="cm-label">False Negatives (FN)</span>
              <span className="cm-value">{currentModel.confusionMatrix.fn.toLocaleString()}</span>
              <small>Fraud transactions missed</small>
            </div>
            <div className="cm-cell cm-cell--tp">
              <span className="cm-label">True Positives (TP)</span>
              <span className="cm-value">{currentModel.confusionMatrix.tp.toLocaleString()}</span>
              <small>Fraud transactions caught (Recall: {(currentModel.recall * 100).toFixed(1)}%)</small>
            </div>
          </div>

          <div className="detailed-metrics-table">
            <div className="metric-row">
              <span>Precision (Positive Predictive Value)</span>
              <b>{(currentModel.precision * 100).toFixed(1)}%</b>
            </div>
            <div className="metric-row">
              <span>Recall (Sensitivity / Detection Rate)</span>
              <b>{(currentModel.recall * 100).toFixed(1)}%</b>
            </div>
            <div className="metric-row">
              <span>Specificity (True Negative Rate)</span>
              <b>{(currentModel.specificity * 100).toFixed(1)}%</b>
            </div>
            <div className="metric-row">
              <span>False Positive Rate (FPR)</span>
              <b>{(currentModel.falsePositiveRate * 100).toFixed(2)}%</b>
            </div>
            <div className="metric-row">
              <span>Brier Score (Mean Squared Probability Error)</span>
              <b>{currentModel.brierScore.toFixed(4)}</b>
            </div>
            <div className="metric-row">
              <span>Expected Calibration Error (ECE)</span>
              <b>{currentModel.ece.toFixed(4)}</b>
            </div>
            <div className="metric-row">
              <span>Decision Threshold</span>
              <b>{currentModel.threshold.toFixed(3)}</b>
            </div>
          </div>
        </div>

        {/* Right: Feature Importance & Calibration Chart */}
        <div className="glass-card panel-card">
          <div className="panel-header">
            <div>
              <h3>Feature Importance Ranking</h3>
              <span className="panel-sub">Relative split/gain contributions for {currentModel.name}</span>
            </div>
          </div>

          <div className="feature-importance-bars">
            {currentModel.featureImportance.map((feat, idx) => (
              <div key={idx} className="feat-bar-row">
                <div className="feat-bar-label">
                  <span>{feat.feature}</span>
                  <b>{(feat.importance * 100).toFixed(1)}%</b>
                </div>
                <div className="feat-bar-track">
                  <div className="feat-bar-fill" style={{ width: `${Math.min(100, feat.importance * 100)}%` }} />
                </div>
              </div>
            ))}
          </div>

          <div style={{ marginTop: '1.25rem' }}>
            <h4 style={{ fontSize: '0.9rem', marginBottom: '0.5rem', color: '#e2e8f0' }}>
              Probability Calibration Comparison (Brier &amp; ECE)
            </h4>
            <EChartWrapper ariaLabel="Recorded probability calibration: Brier score and ECE; lower is better"
              option={calibrationChartOption}
              height={210}
            />
          </div>

          <div className="benchmark-takeaway-card" style={{ marginTop: '0.85rem' }}>
            <h4>Calibration &amp; Reliability Invariant</h4>
            <p>
              <b>Why Probability Calibration Matters:</b> Uncalibrated gradient boosted trees often output skewed probabilities.
              Applying <b>Platt Sigmoid Scaling</b> on the dedicated calibration fold yields an Expected Calibration Error (ECE) of <b>{currentModel.ece.toFixed(4)}</b> and Brier Score of <b>{currentModel.brierScore.toFixed(4)}</b>.
            </p>
          </div>
        </div>
      </div>
    </div>
  )
}
