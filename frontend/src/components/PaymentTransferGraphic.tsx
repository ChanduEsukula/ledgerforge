import { EnergyRibbonTransfer, type TransferRibbonState } from "./transfer/EnergyRibbonTransfer"

export type TransferGraphicState = TransferRibbonState

interface PaymentTransferGraphicProps {
  sourceName: string
  destinationName: string
  amountFormatted: string
  state: TransferGraphicState
  statusMessage?: string
  receiptId?: string
  sourceBalance?: number
  destinationBalance?: number
  paused?: boolean
}

export function PaymentTransferGraphic(props: PaymentTransferGraphicProps) {
  return <EnergyRibbonTransfer {...props} />
}
