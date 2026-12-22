import { Card } from '@astryxdesign/core/Card'
import { useMediaQuery } from '@astryxdesign/core/hooks'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { Text } from '@astryxdesign/core/Text'
import {
  Bar,
  CartesianGrid,
  ComposedChart,
  Line,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from 'recharts'
import { formatNumber, formatShortDate } from '../format/format.ts'
import type { ComboChartProps } from './comboChartTypes.ts'

const BAR_COLOR = 'var(--color-data-categorical-blue)'
const LINE_COLOR = 'var(--color-data-categorical-orange)'
const AXIS_TICK = { fill: 'var(--color-text-secondary)', fontSize: 'var(--font-size-sm)' }
const CHART_HEIGHT = 280

type TooltipEntry = { dataKey?: unknown; value?: unknown }

type ChartTooltipProps = ComboChartProps & {
  active?: boolean
  payload?: readonly TooltipEntry[]
  label?: unknown
}

function ChartTooltip({ active, payload, label, barName, lineName, formatBar, formatLine }: ChartTooltipProps) {
  if (!active || !payload?.length || typeof label !== 'string') return null
  const value = (key: string) => {
    const entry = payload.find((item) => item.dataKey === key)
    return typeof entry?.value === 'number' ? entry.value : 0
  }
  return (
    <Card padding={3} elevation="low">
      <VStack gap={1}>
        <Text type="supporting" color="secondary">
          {formatShortDate(label)}
        </Text>
        <Text type="supporting">
          {barName}: {(formatBar ?? formatNumber)(value('bar'))}
        </Text>
        <Text type="supporting">
          {lineName}: {(formatLine ?? formatNumber)(value('line'))}
        </Text>
      </VStack>
    </Card>
  )
}

/**
 * Daily bars (left axis) with a line on its own scale (right axis). Decorative for assistive
 * technology: ChartFigure carries the same numbers as a summary and a table.
 */
export function ComboChart(props: ComboChartProps) {
  const { data, barName, lineName, formatLine } = props
  const isReducedMotion = useMediaQuery('(prefers-reduced-motion: reduce)')

  return (
    <VStack gap={3} aria-hidden="true">
      <ResponsiveContainer width="100%" height={CHART_HEIGHT} initialDimension={{ width: 600, height: CHART_HEIGHT }}>
        <ComposedChart data={[...data]} accessibilityLayer={false} margin={{ top: 8, right: 8, bottom: 0, left: 0 }}>
          <CartesianGrid vertical={false} stroke="var(--color-border)" />
          <XAxis
            dataKey="date"
            tickFormatter={(value: string) => formatShortDate(value)}
            tick={AXIS_TICK}
            axisLine={false}
            tickLine={false}
            minTickGap={16}
          />
          <YAxis yAxisId="bar" allowDecimals={false} tick={AXIS_TICK} axisLine={false} tickLine={false} width={40} />
          <YAxis
            yAxisId="line"
            orientation="right"
            allowDecimals={false}
            tick={AXIS_TICK}
            tickFormatter={(value: number) => (formatLine ? formatNumber(value) : String(value))}
            axisLine={false}
            tickLine={false}
            width={formatLine ? 88 : 40}
          />
          <Tooltip
            content={(tooltip) => (
              <ChartTooltip {...props} active={tooltip.active} payload={tooltip.payload} label={tooltip.label} />
            )}
            cursor={{ fill: 'var(--color-border)' }}
          />
          <Bar
            yAxisId="bar"
            dataKey="bar"
            name={barName}
            fill={BAR_COLOR}
            radius={[4, 4, 0, 0]}
            isAnimationActive={!isReducedMotion}
          />
          <Line
            yAxisId="line"
            type="monotone"
            dataKey="line"
            name={lineName}
            stroke={LINE_COLOR}
            strokeWidth={2}
            dot={false}
            isAnimationActive={!isReducedMotion}
          />
        </ComposedChart>
      </ResponsiveContainer>
      {/* Each name with a piece of its series, in the chart's own colors. */}
      <HStack gap={6} vAlign="center" wrap="wrap">
        <HStack gap={2} vAlign="center">
          <svg width={12} height={12}>
            <rect width={12} height={12} rx={2} fill={BAR_COLOR} />
          </svg>
          <Text type="supporting" color="secondary">
            {barName}
          </Text>
        </HStack>
        <HStack gap={2} vAlign="center">
          <svg width={16} height={12}>
            <line x1={0} x2={16} y1={6} y2={6} stroke={LINE_COLOR} strokeWidth={2} />
          </svg>
          <Text type="supporting" color="secondary">
            {lineName}
          </Text>
        </HStack>
      </HStack>
    </VStack>
  )
}
