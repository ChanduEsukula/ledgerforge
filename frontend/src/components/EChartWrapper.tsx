import React, { useEffect, useRef } from 'react'
import { useMotionPaused } from '../motion/MotionPrimitives'
import * as echarts from 'echarts/core'
import { BarChart, LineChart } from 'echarts/charts'
import { GridComponent, TooltipComponent, LegendComponent } from 'echarts/components'
import { CanvasRenderer } from 'echarts/renderers'

echarts.use([BarChart, LineChart, GridComponent, TooltipComponent, LegendComponent, CanvasRenderer])

export interface EChartWrapperProps {
  option: echarts.EChartsCoreOption
  height?: number | string
  className?: string
  ariaLabel?: string
}

/**
 * Responsive, tree-shaken, dark-themed Apache ECharts wrapper with ResizeObserver and proper disposal.
 */
export const EChartWrapper: React.FC<EChartWrapperProps> = ({
  option,
  height = 280,
  className = '',
  ariaLabel = 'Interactive financial chart',
}) => {
  const paused = useMotionPaused()
  const containerRef = useRef<HTMLDivElement | null>(null)
  const chartRef = useRef<echarts.ECharts | null>(null)

  useEffect(() => {
    const el = containerRef.current
    if (!el) return

    const instance = echarts.init(el, undefined, { renderer: 'canvas' })
    chartRef.current = instance

    const ro = new ResizeObserver(() => {
      if (chartRef.current && !chartRef.current.isDisposed()) {
        chartRef.current.resize()
      }
    })
    ro.observe(el)

    return () => {
      ro.disconnect()
      if (!instance.isDisposed()) {
        instance.dispose()
      }
      chartRef.current = null
    }
  }, [])

  useEffect(() => {
    const instance = chartRef.current
    if (!instance || instance.isDisposed()) return
    const prefersReduced = paused ||
      typeof window !== 'undefined' &&
      window.matchMedia?.('(prefers-reduced-motion: reduce)').matches

    instance.setOption(
      {
        backgroundColor: 'transparent',
        color: ['#38bdf8', '#a78bfa', '#6ee7b7', '#fcd34d', '#fda4af'],
        textStyle: { color: '#cbd5e1', fontFamily: 'system-ui, sans-serif', fontSize: 12 },
        animation: !prefersReduced,
        animationDuration: prefersReduced ? 0 : 520,
        animationEasing: 'cubicOut',
        ...option,
        xAxis: { ...option.xAxis as object, axisLabel: { fontSize: 11, interval: 0, width: 115, overflow: 'break', ...(option.xAxis as { axisLabel?: object })?.axisLabel } },
        media: [{ query: { maxWidth: 500 }, option: {
          legend: { type: 'scroll', textStyle: { fontSize: 11, color: '#cbd5e1' } },
          grid: { left: 42, right: 16, top: 48, bottom: 85 },
          xAxis: { axisLabel: { interval: 0, rotate: 25, width: 85, overflow: 'break', fontSize: 11 } },
        } }],
      },
      { notMerge: true }
    )
  }, [option, paused])

  return (
    <div
      ref={containerRef}
      role="img"
      aria-label={ariaLabel}
      className={`echart-container ${className}`}
      style={{ width: '100%', height: typeof height === 'number' ? `${height}px` : height }}
    />
  )
}
