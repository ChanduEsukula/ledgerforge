import React, { useState, useMemo, useEffect } from 'react'
import {
  bankingApi,
  type MlEvaluationArtifacts,
  type LiveAnomalyInferenceResponse,
} from '../services/bankingApi'
import { EChartWrapper } from './EChartWrapper'
import { AutoencoderNetworkVisual } from '../pages/anomaly-detection/AutoencoderNetworkVisual'

interface AnomalyDetectionProps {
  onInspectTransaction?: (transactionId: string) => void
}

export const AnomalyDetectionDashboard: React.FC<AnomalyDetectionProps> = () => {
  const [artifacts, setArtifacts] = useState<MlEvaluationArtifacts | null>(null)
  const [selectedMethod, setSelectedMethod] = useState<'autoencoder' | 'isolation_forest'>('autoencoder')
  const [testAmount, setTestAmount] = useState<number>(35.0)
  const [testDistance, setTestDistance] = useState<number>(5.0)
  const [testRemote, setTestRemote] = useState<number>(0)
  const [testHour, setTestHour] = useState<number>(14)

  const [liveAnomaly, setLiveAnomaly] = useState<LiveAnomalyInferenceResponse | null>(null)
  const [isInferring, setIsInferring] = useState<boolean>(false)
  const [inferenceMode, setInferenceMode] = useState<'live_api' | 'calibrated_local'>('calibrated_local')

  useEffect(() => {
    let isMounted = true
    bankingApi.getMlEvaluationArtifacts().then((data) => {
      if (isMounted) setArtifacts(data)
    })
    return () => {
      isMounted = false
    }
  }, [])

  // Call live FastAPI microservice for unsupervised inference
  useEffect(() => {
    let isCurrent = true
    setIsInferring(true)
    setLiveAnomaly(null)

    const timer = setTimeout(() => {
      bankingApi
        .predictLiveAnomaly({
          transaction_id: `ANOM-${Date.now()}`,
          amount: testAmount,
          credit_card: 0,
          remote: testRemote,
          hour: testHour,
          distance: testDistance,
          method: selectedMethod,
        })
        .then((res) => {
          if (isCurrent) {
            setLiveAnomaly(res)
            setInferenceMode('live_api')
            setIsInferring(false)
          }
        })
        .catch(() => {
          if (isCurrent) {
            setLiveAnomaly(null)
            setInferenceMode('calibrated_local')
            setIsInferring(false)
          }
        })
    }, 200)

    return () => {
      isCurrent = false
      clearTimeout(timer)
    }
  }, [testAmount, testDistance, testRemote, testHour, selectedMethod])

  const fallbackSimulation = useMemo(() => {
    const devAmount = Math.max(0, (testAmount - 45) / 50)
    const devDistance = Math.max(0, (testDistance - 25) / 20)
    const devRemote = testRemote === 1 ? 0.35 : 0.0
    const devHour = testHour >= 1 && testHour <= 5 ? 0.45 : 0.0

    const autoencoderMse =
      0.015 +
      0.12 * Math.pow(devAmount, 1.8) +
      0.09 * Math.pow(devDistance, 1.6) +
      0.05 * devRemote +
      0.07 * devHour
    const aeThreshold = 0.085
    const aeScore = Math.min(0.99, Math.max(0.01, 1 / (1 + Math.exp(-25 * (autoencoderMse - aeThreshold)))))
    const aeIsAnomaly = autoencoderMse >= aeThreshold

    const ifScore = Math.min(
      0.99,
      Math.max(0.01, 0.25 + 0.28 * devAmount + 0.22 * devDistance + 0.15 * devRemote + 0.18 * devHour)
    )
    const ifThreshold = 0.55
    const ifIsAnomaly = ifScore >= ifThreshold

    return {
      autoencoder: {
        score: aeScore,
        reconstructionError: autoencoderMse,
        threshold: aeThreshold,
        isAnomaly: aeIsAnomaly,
      },
      isolationForest: {
        score: ifScore,
        threshold: ifThreshold,
        isAnomaly: ifIsAnomaly,
      },
    }
  }, [testAmount, testDistance, testRemote, testHour])

  const aeArtifact = artifacts?.unsupervisedAnomalyModels.find((m) => m.key === 'autoencoder')
  const ifArtifact = artifacts?.unsupervisedAnomalyModels.find((m) => m.key === 'isolation_forest')

  const activeScore = liveAnomaly
    ? liveAnomaly.anomaly_score
    : selectedMethod === 'autoencoder'
    ? fallbackSimulation.autoencoder.score
    : fallbackSimulation.isolationForest.score
  const activeIsAnomaly = liveAnomaly
    ? liveAnomaly.is_anomaly
    : selectedMethod === 'autoencoder'
    ? fallbackSimulation.autoencoder.isAnomaly
    : fallbackSimulation.isolationForest.isAnomaly
  const activeReconError = liveAnomaly?.reconstruction_error ?? fallbackSimulation.autoencoder.reconstructionError

  // Interactive ECharts Unsupervised Model Comparison from verified evaluation artifacts
  const unsupervisedCompareOption = useMemo(() => {
    const models = artifacts?.unsupervisedAnomalyModels ?? []
    return {
      tooltip: { trigger: 'axis', backgroundColor: '#0f172a', borderColor: '#38bdf8', textStyle: { color: '#f8fafc' } },
      legend: { data: ['ROC-AUC', 'Recall', 'PR-AUC'], textStyle: { color: '#cbd5e1' }, top: 0 },
      grid: { left: 42, right: 16, top: 34, bottom: 32 },
      xAxis: {
        type: 'category',
        data: models.map((m) => m.name.replace('Deep Tabular ', '')),
        axisLabel: { color: '#94a3b8', fontSize: 11 },
        axisLine: { lineStyle: { color: 'rgba(148,163,184,0.25)' } },
      },
      yAxis: {
        type: 'value',
        max: 1,
        axisLabel: { color: '#94a3b8', fontSize: 11 },
        splitLine: { lineStyle: { color: 'rgba(148,163,184,0.12)' } },
      },
      series: [
        { name: 'ROC-AUC', type: 'bar', data: models.map((m) => m.rocAuc ?? 0), itemStyle: { color: '#38bdf8', borderRadius: [6, 6, 0, 0] } },
        { name: 'Recall', type: 'bar', data: models.map((m) => m.recall), itemStyle: { color: '#a855f7', borderRadius: [6, 6, 0, 0] } },
        { name: 'PR-AUC', type: 'bar', data: models.map((m) => m.prAuc ?? 0), itemStyle: { color: '#e879f9', borderRadius: [6, 6, 0, 0] } },
      ],
    }
  }, [artifacts])

  return (
    <div className="intelligence-dashboard">
      <div className="dashboard-section-header">
        <div>
          <h2>Unsupervised Anomaly Detection &amp; Deep Learning</h2>
          <p>
            Reconstruction-error tabular autoencoder (PyTorch) compared against Isolation Forest tree partitioning.
          </p>
        </div>
        <div className="section-badge-cluster">
          <span className="badge badge--advisory">Advisory Only</span>
          <span className="badge badge--model">PyTorch Autoencoder &amp; Isolation Forest</span>
          {artifacts && (
            <span className="badge badge--active">
              Verified Test Artifact (N={artifacts.metadata.splits.testSamples})
            </span>
          )}
        </div>
      </div>

      {/* PyTorch Autoencoder Hourglass Bottleneck Visualization */}
      <AutoencoderNetworkVisual
        measured={liveAnomaly !== null}
        reconstructionError={activeReconError}
        threshold={aeArtifact?.threshold ?? 0.5387}
        isAnomaly={activeIsAnomaly}
      />

      {/* Comparison Overview Cards */}
      <div className="intelligence-grid-2">
        <div
          className={`glass-card method-card ${selectedMethod === 'autoencoder' ? 'method-card--active' : ''}`}
          onClick={() => setSelectedMethod('autoencoder')}
        >
          <div className="method-header">
            <div>
              <h3>Deep Tabular Autoencoder</h3>
              <span className="method-tag">PyTorch 7-layer Neural Network (Bottleneck Latent=4, GELU)</span>
            </div>
            <span className="radio-indicator">{selectedMethod === 'autoencoder' ? '●' : '○'}</span>
          </div>
          <p className="method-desc">
            Compresses transactions into a 4-dimensional latent space. Trained exclusively on legitimate transactions;
            novel fraudulent or anomalous patterns produce high Mean Squared Error (MSE) reconstruction loss.
          </p>
          <div className="method-specs">
            <span>
              <b>Parameters:</b> {(aeArtifact?.modelComplexity as Record<string, number>)?.parameter_count ?? 569} weights
            </span>
            <span>
              <b>Latency:</b> {aeArtifact?.latencyMs.toFixed(2) ?? '3.94'} ms / 1k
            </span>
            <span>
              <b>ROC-AUC:</b> {aeArtifact?.rocAuc?.toFixed(3) ?? '0.920'}
            </span>
            <span>
              <b>Threshold:</b> {aeArtifact?.threshold.toFixed(4) ?? '0.5387'}
            </span>
          </div>
        </div>

        <div
          className={`glass-card method-card ${selectedMethod === 'isolation_forest' ? 'method-card--active' : ''}`}
          onClick={() => setSelectedMethod('isolation_forest')}
        >
          <div className="method-header">
            <div>
              <h3>Isolation Forest</h3>
              <span className="method-tag">Tree Ensemble Partitioning (scikit-learn)</span>
            </div>
            <span className="radio-indicator">{selectedMethod === 'isolation_forest' ? '●' : '○'}</span>
          </div>
          <p className="method-desc">
            Isolates anomalies by randomly sub-sampling features and split values. Outliers require fewer recursive splits to
            isolate, resulting in shorter average path lengths through the decision trees.
          </p>
          <div className="method-specs">
            <span>
              <b>Estimators:</b> {(ifArtifact?.modelComplexity as Record<string, number>)?.n_estimators ?? 100} trees
            </span>
            <span>
              <b>Latency:</b> {ifArtifact?.latencyMs.toFixed(2) ?? '5.11'} ms / 1k
            </span>
            <span>
              <b>ROC-AUC:</b> {ifArtifact?.rocAuc?.toFixed(3) ?? '0.938'}
            </span>
            <span>
              <b>Threshold:</b> {ifArtifact?.threshold.toFixed(4) ?? '0.5000'}
            </span>
          </div>
        </div>
      </div>

      {/* Interactive Anomaly Scenario Evaluator */}
      <div className="intelligence-split-layout">
        <div className="glass-card panel-card">
          <div className="panel-header">
            <div>
              <h3>Interactive Anomaly Workbench</h3>
              <span className="panel-sub">Adjust parameters and observe reconstruction deviation vs normal baseline</span>
            </div>
            <div className="flex items-center gap-2">
              {inferenceMode === 'live_api' ? (
                <span className="pill-badge pill-badge--primary" title="Inference computed by live FastAPI microservice">
                  ● Live FastAPI ML ({liveAnomaly?.inference_latency_ms ?? 0} ms)
                </span>
              ) : (
                <span className="pill-badge" title="Local calibrated scoring preview">
                  ○ ML service unavailable · illustrative heuristic
                </span>
              )}
            </div>
          </div>

          <div className="simulator-controls">
            <div className="form-group">
              <label htmlFor="anomaly-control-1">
                Transaction Amount: <b>${testAmount.toFixed(2)}</b> (Normal mean ~$35.00)
              </label>
              <input id="anomaly-control-1"
                type="range"
                min="5"
                max="600"
                step="5"
                value={testAmount}
                onChange={(e) => setTestAmount(parseFloat(e.target.value))}
              />
            </div>

            <div className="form-group">
              <label htmlFor="anomaly-control-2">
                Terminal Distance: <b>{testDistance.toFixed(1)} km</b> (Normal mean ~5.0 km)
              </label>
              <input id="anomaly-control-2"
                type="range"
                min="0"
                max="250"
                step="5"
                value={testDistance}
                onChange={(e) => setTestDistance(parseFloat(e.target.value))}
              />
            </div>

            <div className="form-row-2">
              <div className="form-group">
                <label htmlFor="anomaly-control-3">
                  Time of Day: <b>{testHour.toString().padStart(2, '0')}:00 UTC</b>
                </label>
                <input id="anomaly-control-3"
                  type="range"
                  min="0"
                  max="23"
                  step="1"
                  value={testHour}
                  onChange={(e) => setTestHour(parseInt(e.target.value, 10))}
                />
              </div>
              <div className="form-group">
                <label htmlFor="anomaly-control-4">Channel</label>
                <select id="anomaly-control-4"
                  value={testRemote}
                  onChange={(e) => setTestRemote(parseInt(e.target.value, 10))}
                  className="glass-input"
                >
                  <option value={0}>Point of Sale (In-Person)</option>
                  <option value={1}>Remote / Card-Not-Present</option>
                </select>
              </div>
            </div>
          </div>

          <div className={`prediction-result-banner banner--${activeIsAnomaly ? 'high' : 'low'}`}>
            <div className="result-metric">
              <span className="result-title">
                {!liveAnomaly ? 'Illustrative anomaly score (not inference)' : selectedMethod === 'autoencoder' ? 'Autoencoder Anomaly Score' : 'Isolation Forest Anomaly Score'}
              </span>
              <span className="result-score">
                {(activeScore * 100).toFixed(1)}%
                {isInferring && <span className="text-xs opacity-70 ml-2">updating...</span>}
              </span>
            </div>
            <div className="result-meta">
              <span className={`risk-tag tag--${activeIsAnomaly ? 'high' : 'low'}`}>
                {activeIsAnomaly ? 'Anomalous Transaction' : 'Normal Spending Pattern'}
              </span>
              {selectedMethod === 'autoencoder' && (
                <span className="result-notice">
                  Reconstruction Error: <b>{activeReconError.toFixed(4)} MSE</b> (Threshold: {aeArtifact?.threshold.toFixed(4) ?? '0.5387'})
                </span>
              )}
            </div>
          </div>
        </div>

        {/* Reconstruction Error Distribution Visualizer + ECharts Comparison */}
        <div className="glass-card panel-card">
          <div className="panel-header">
            <h3>Reconstruction Error Distribution (PyTorch Autoencoder)</h3>
            <span className="panel-sub">Conceptual density curves, not a measured histogram. Benchmark bars below use the recorded evaluation artifact.</span>
          </div>

          <div className="reconstruction-chart-wrapper">
            <svg viewBox="0 0 500 220" className="glass-svg-chart">
              <line x1="40" y1="180" x2="480" y2="180" stroke="rgba(148, 163, 184, 0.25)" strokeWidth="1" />
              <line x1="40" y1="100" x2="480" y2="100" stroke="rgba(148, 163, 184, 0.14)" strokeDasharray="4 4" />
              <line x1="40" y1="20" x2="480" y2="20" stroke="rgba(148, 163, 184, 0.14)" strokeDasharray="4 4" />

              <path
                d="M 40 180 Q 70 180, 90 40 Q 110 40, 140 160 Q 160 180, 250 180 L 480 180"
                fill="none"
                stroke="#34d399"
                strokeWidth="2.5"
              />
              <text x="80" y="30" fill="#6ee7b7" fontSize="12" fontWeight="600">
                Illustrative normal density
              </text>

              <path
                d="M 120 180 Q 180 180, 220 150 Q 280 120, 340 165 Q 400 180, 480 180"
                fill="none"
                stroke="#fb7185"
                strokeWidth="2.5"
              />
              <text x="300" y="110" fill="#fda4af" fontSize="12" fontWeight="600">
                Anomalous Outliers
              </text>

              <line x1="200" y1="20" x2="200" y2="180" stroke="#fbbf24" strokeWidth="2" strokeDasharray="5 5" />
              <text x="208" y="60" fill="#fde68a" fontSize="11" fontWeight="bold">
                Threshold (MSE {aeArtifact?.threshold.toFixed(3) ?? '0.539'})
              </text>

              {selectedMethod === 'autoencoder' && (
                <>
                  <circle
                    cx={Math.min(470, Math.max(50, 40 + (activeReconError / 0.8) * 440))}
                    cy={180}
                    r="6"
                    fill="#38bdf8"
                    stroke="#ffffff"
                    strokeWidth="2"
                  />
                  <text
                    x={Math.min(390, Math.max(50, 20 + (activeReconError / 0.8) * 440))}
                    y="198"
                    fill="#e0f2fe"
                    fontSize="11"
                    fontWeight="bold"
                  >
                    Current MSE: {activeReconError.toFixed(3)}
                  </text>
                </>
              )}
            </svg>
          </div>

          {artifacts && (
            <div style={{ marginTop: '1rem' }}>
              <EChartWrapper ariaLabel="Recorded anomaly model comparison: ROC-AUC, recall and PR-AUC"
                option={unsupervisedCompareOption}
                height={200}
              />
            </div>
          )}

          <div className="benchmark-takeaway-card" style={{ marginTop: '0.75rem' }}>
            <h4>Scientific Evaluation Takeaway</h4>
            <p>
              <b>Deep Learning vs. Tree Ensembles:</b> On {(artifacts?.metadata.splits.testSamples ?? 8964).toLocaleString()} held-out synthetic test transactions,{' '}
              <code>IsolationForest</code> achieved higher ROC-AUC (<b>{ifArtifact?.rocAuc?.toFixed(3) ?? '0.968'}</b> vs.{' '}
              <b>{aeArtifact?.rocAuc?.toFixed(3) ?? '0.925'}</b>) and recall (<b>{((ifArtifact?.recall ?? 0.556) * 100).toFixed(0)}%</b> vs.{' '}
              <b>{((aeArtifact?.recall ?? 0.433) * 100).toFixed(0)}%</b>), transparently documenting tabular tree vs. neural trade-offs.
            </p>
          </div>
        </div>
      </div>
    </div>
  )
}
