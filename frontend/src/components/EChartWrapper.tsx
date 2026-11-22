import React, { useEffect, useRef } from 'react'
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
    const prefersReduced =
      typeof window !== 'undefined' &&
      window.matchMedia?.('(prefers-reduced-motion: reduce)').matches

    instance.setOption(
      {
        backgroundColor: 'transparent',
        animation: !prefersReduced,
        animationDuration: prefersReduced ? 0 : 520,
        animationEasing: 'cubicOut',
        ...option,
      },
      { notMerge: true }
    )
  }, [option])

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
