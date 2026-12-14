import { describe, expect, it } from 'vitest'
import { amountInWords, formatMoney, fromPaise, integerToWords, toPaise } from './money'

describe('money', () => {
  it('parses rupee strings into paise without floating point error', () => {
    expect(toPaise('1250')).toBe(125000)
    expect(toPaise('1,25,000.5')).toBe(12500050)
    expect(toPaise('0.10')).toBe(10)
    expect(toPaise('19.99')).toBe(1999)
    expect(toPaise('12.345')).toBeNull()
    expect(toPaise('-5')).toBeNull()
    expect(toPaise('abc')).toBeNull()
  })

  it('formats paise back to API strings', () => {
    expect(fromPaise(125000)).toBe('1250.00')
    expect(fromPaise(5)).toBe('0.05')
  })

  it('uses Indian digit grouping', () => {
    expect(formatMoney('12500050.00')).toBe('1,25,00,050.00')
  })

  it('writes amounts in the Indian system', () => {
    expect(integerToWords(125050)).toBe('one lakh twenty-five thousand fifty')
    expect(integerToWords(20000000)).toBe('two crore')
    expect(integerToWords(101)).toBe('one hundred one')
    expect(amountInWords(5000075)).toBe('Rupees fifty thousand and seventy-five paise only')
  })
})
