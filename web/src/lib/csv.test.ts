import { describe, expect, it } from 'vitest'
import { parseCsv, rowsToObjects, toCsvLine } from './csv'

describe('parseCsv', () => {
  it('reads Excel CSV with BOM, quotes, Kannada and a blank last line', () => {
    const rows = parseCsv('﻿old_member_no,name_kn,address_en\r\n101,ರವಿ,"Main road, Kaladagi"\r\n102,"ಲಕ್ಷ್ಮಿ ""ಅಕ್ಕ""",x\r\n,,\r\n')
    expect(rows).toEqual([['old_member_no', 'name_kn', 'address_en'], ['101', 'ರವಿ', 'Main road, Kaladagi'], ['102', 'ಲಕ್ಷ್ಮಿ "ಅಕ್ಕ"', 'x']])
  })
  it('handles semicolon files and line breaks inside quotes', () => {
    expect(parseCsv('a;b\n"1\n2";3')).toEqual([['a', 'b'], ['1\n2', '3']])
  })
  it('keys records by normalised headers', () => {
    const { records } = rowsToObjects([['Old Member No', 'Savings Balance'], ['7', '1,500.00']])
    expect(records[0]).toEqual({ old_member_no: '7', savings_balance: '1,500.00' })
  })
  it('quotes and neutralises fields for writing', () => {
    expect(toCsvLine(['a,b', '=SUM(A1)', '-12.50', null])).toBe('"a,b",\'=SUM(A1),-12.50,')
  })
})
