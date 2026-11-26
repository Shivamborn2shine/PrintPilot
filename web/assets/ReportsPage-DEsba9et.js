const __vite__mapDeps=(i,m=__vite__mapDeps,d=(m.f||(m.f=["./PLReport-BlBVu_Jd.js","./rolldown-runtime-DAXXjFlN.js","./antd-CL5i3Yw2.js","./query-Pr9_d_X5.js","./motion-G-oyy2EH.js","./lucide-react-DGQ0hGyR.js","./api-DaPpnJ4h.js","./middleware-Dg6tlrOr.js","./index-BjtIi3T1.js","./react-B48ClZTK.js","./react-rptWOpCb.css","./db-DMCygWjX.js","./posService-BZB3uvje.js","./subscriptionService-EOYUVsnN.js","./subscriptionStore-C5Tw8C1S.js","./blobActions-CQerNLNW.js","./priceBarcodeService-De0VVtdT.js","./orderService-C3fgeX5r.js","./productService-GIP_TNN7.js","./index-BptMozKN.css","./CartesianChart-DShuXvXq.js","./with-selector-HxbFIywh.js","./BarChart-D-JJlX35.js","./CartesianGrid-DQTDvln7.js","./reportService-CiCZErNo.js","./ReportsPage.module-Bc8AfY3k.js","./ReportsPage-CQZ1fAtK.css","./MonthlyReport-APDXWADT.js","./Legend-Cr4F_bGu.js","./AreaChart-DKiDcArX.js","./ReceivablesReport-D7nebSbI.js","./SalesHistoryDrawer-BVwfALpe.js","./SalesHistoryDrawer-Cu4QtKJO.css","./PayablesReport-J9xbgmh3.js","./PurchaseDetailPanel-DB2_tPNq.js","./purchaseService-SZRIVL2j.js","./PurchaseDetailPanel-D8f067Dl.css","./StockValuationReport-BmOWAtan.js","./ITCReport-CKzXTLIy.js","./financeService-E1cUgO95.js","./GSTR1Report-CKmCzqjj.js","./GSTR3BReport-A_ep9krc.js","./RawMaterialStockValuationReport-DCY6qbcs.js","./RawMaterialConsumptionReport-CSjIQ3C4.js","./html2pdf-SyVOIZ-J.js","./html2canvas--BmZEMPi.js"])))=>i.map(i=>d[i]);
import{o as e}from"./rolldown-runtime-DAXXjFlN.js";import{Jt as t,j as n,l as r}from"./antd-CL5i3Yw2.js";import{b as i,x as a}from"./react-B48ClZTK.js";import{i as o,n as s}from"./query-Pr9_d_X5.js";import{n as c,r as l,t as u}from"./motion-G-oyy2EH.js";import{Mr as d,Nr as f,Rn as p,ct as m,ir as h,xt as g}from"./lucide-react-DGQ0hGyR.js";import{i as _,r as v,t as y}from"./api-DaPpnJ4h.js";import{t as b}from"./db-DMCygWjX.js";import{Ft as x,J as S,jt as C}from"./index-BjtIi3T1.js";import{t as w}from"./jszip.min-DldKmmbL.js";import{n as T,t as E}from"./csv-DXJ0nHfU.js";import{t as D}from"./exportExcel-BJb5vsaD.js";import{t as O}from"./Finance.module-BeMNrZa6.js";import{t as k}from"./reportService-CiCZErNo.js";r();var ee=e(w(),1),A=e(t(),1),j=l(),M=({activeTab:e,fromDate:t,toDate:n,setFromDate:r,setToDate:i,year:a,setYear:o,search:c,setSearch:l,overdueOnly:u,setOverdueOnly:p,categoryId:_,setCategoryId:v,lowStockOnly:b,setLowStockOnly:x,onPrint:S,onExportCSV:C,onExportExcel:w})=>{let{data:T=[]}=s({queryKey:[`product-categories`],queryFn:()=>y.get(`/masters/get-product-category/`).then(e=>e.data),enabled:e===`stock`||e===`raw_material_stock`}),E=e=>{let t=new Date,n=t.getFullYear(),a=t.getMonth(),o=``,s=``;if(e===`this-month`)o=new Date(n,a,1).toISOString().split(`T`)[0],s=t.toISOString().split(`T`)[0];else if(e===`last-month`)o=new Date(n,a-1,1).toISOString().split(`T`)[0],s=new Date(n,a,0).toISOString().split(`T`)[0];else if(e===`this-quarter`){let e=3;e=a>=3&&a<=5?3:a>=6&&a<=8?6:a>=9&&a<=11?9:0,o=new Date(n,e,1).toISOString().split(`T`)[0],s=t.toISOString().split(`T`)[0]}else e===`this-fy`&&(o=`${a>=3?n:n-1}-04-01`,s=t.toISOString().split(`T`)[0]);r(o),i(s)};return(0,A.useEffect)(()=>{(!t||!n)&&E(`this-month`)},[]),(0,j.jsxs)(`div`,{style:{display:`flex`,justifyContent:`space-between`,alignItems:`center`,padding:`16px 24px`,background:`var(--bg)`,marginBottom:`28px`,flexWrap:`wrap`,gap:`20px`},children:[(0,j.jsxs)(`div`,{style:{display:`flex`,alignItems:`center`,gap:`24px`,flexWrap:`wrap`},children:[(e===`pl`||e===`itc`||e===`gstr1`||e===`gstr3b`||e===`raw_material_consumption`)&&(0,j.jsxs)(j.Fragment,{children:[(0,j.jsxs)(`div`,{style:{display:`flex`,alignItems:`center`,gap:`12px`},children:[(0,j.jsxs)(`div`,{style:{display:`flex`,flexDirection:`column`},children:[(0,j.jsx)(`span`,{style:{fontSize:`11px`,color:`var(--text-secondary)`,marginBottom:`2px`},children:`From`}),(0,j.jsx)(`input`,{type:`date`,value:t,onChange:e=>r(e.target.value),style:{border:`none`,borderBottom:`2px solid var(--border)`,padding:`4px 0`,fontSize:`13.5px`,outline:`none`,background:`transparent`,color:`var(--text-primary)`}})]}),(0,j.jsx)(`span`,{style:{color:`var(--text-secondary)`,fontSize:`13px`,paddingTop:`12px`},children:`to`}),(0,j.jsxs)(`div`,{style:{display:`flex`,flexDirection:`column`},children:[(0,j.jsx)(`span`,{style:{fontSize:`11px`,color:`var(--text-secondary)`,marginBottom:`2px`},children:`To`}),(0,j.jsx)(`input`,{type:`date`,value:n,onChange:e=>i(e.target.value),style:{border:`none`,borderBottom:`2px solid var(--border)`,padding:`4px 0`,fontSize:`13.5px`,outline:`none`,background:`transparent`,color:`var(--text-primary)`}})]})]}),(0,j.jsx)(`div`,{style:{display:`flex`,gap:`12px`,fontSize:`12.5px`,paddingTop:`12px`},children:[`this-month`,`last-month`,`this-quarter`,`this-fy`].map(e=>(0,j.jsx)(`button`,{onClick:()=>E(e),style:{background:`none`,border:`none`,color:`var(--gold)`,cursor:`pointer`,fontWeight:600,padding:0},children:e.replace(`-`,` `).replace(/\b\w/g,e=>e.toUpperCase())},e))})]}),e===`monthly`&&(0,j.jsxs)(`div`,{style:{display:`flex`,alignItems:`center`,gap:`16px`},children:[(0,j.jsx)(`span`,{style:{fontSize:`13.5px`,fontWeight:600,color:`var(--text-secondary)`},children:`Select Year:`}),(0,j.jsxs)(`div`,{style:{display:`flex`,alignItems:`center`,gap:`8px`},children:[(0,j.jsx)(`button`,{onClick:()=>o(a-1),style:{background:`none`,border:`none`,cursor:`pointer`,color:`var(--gold)`,padding:`4px`},children:(0,j.jsx)(f,{size:20})}),(0,j.jsx)(`strong`,{style:{fontSize:`16px`,color:`var(--text-primary)`,minWidth:`48px`,textAlign:`center`},children:a}),(0,j.jsx)(`button`,{onClick:()=>o(a+1),style:{background:`none`,border:`none`,cursor:`pointer`,color:`var(--gold)`,padding:`4px`},children:(0,j.jsx)(d,{size:20})})]})]}),(e===`receivables`||e===`payables`)&&(0,j.jsxs)(j.Fragment,{children:[(0,j.jsxs)(`div`,{style:{position:`relative`,width:`240px`},children:[(0,j.jsx)(m,{size:15,style:{position:`absolute`,left:0,top:`50%`,transform:`translateY(-50%)`,color:`var(--text-secondary)`}}),(0,j.jsx)(`input`,{type:`text`,placeholder:`Search ${e===`receivables`?`customers`:`suppliers`}…`,value:c,onChange:e=>l(e.target.value),style:{width:`100%`,padding:`6px 0 6px 24px`,border:`none`,borderBottom:`2px solid var(--border)`,fontSize:`13.5px`,outline:`none`,background:`transparent`,color:`var(--text-primary)`}})]}),(0,j.jsx)(`button`,{onClick:()=>p(!u),style:{border:`none`,background:u?`rgba(59, 130, 246, 0.08)`:`var(--bg-chip)`,color:u?`var(--gold)`:`var(--text-secondary)`,padding:`6px 14px`,borderRadius:`20px`,fontSize:`12px`,fontWeight:700,cursor:`pointer`},children:`Overdue Only`})]}),(e===`stock`||e===`raw_material_stock`)&&(0,j.jsxs)(j.Fragment,{children:[(0,j.jsxs)(`div`,{style:{position:`relative`,width:`200px`},children:[(0,j.jsx)(m,{size:15,style:{position:`absolute`,left:0,top:`50%`,transform:`translateY(-50%)`,color:`var(--text-secondary)`}}),(0,j.jsx)(`input`,{type:`text`,placeholder:e===`stock`?`Search products…`:`Search raw materials…`,value:c,onChange:e=>l(e.target.value),style:{width:`100%`,padding:`6px 0 6px 24px`,border:`none`,borderBottom:`2px solid var(--border)`,fontSize:`13.5px`,outline:`none`,background:`transparent`,color:`var(--text-primary)`}})]}),(0,j.jsx)(`div`,{style:{display:`flex`,flexDirection:`column`},children:(0,j.jsxs)(`select`,{value:_,onChange:e=>v(e.target.value),style:{border:`none`,borderBottom:`2px solid var(--border)`,padding:`6px 0`,fontSize:`13px`,background:`transparent`,color:`var(--text-primary)`,outline:`none`,minWidth:`130px`},children:[(0,j.jsx)(`option`,{value:``,children:`All Categories`}),T.map(e=>(0,j.jsx)(`option`,{value:e.id,children:e.name},e.id))]})}),(0,j.jsx)(`button`,{onClick:()=>x(!b),style:{border:`none`,background:b?`rgba(59, 130, 246, 0.08)`:`var(--bg-chip)`,color:b?`var(--gold)`:`var(--text-secondary)`,padding:`6px 14px`,borderRadius:`20px`,fontSize:`12px`,fontWeight:700,cursor:`pointer`},children:`Low Stock Only`})]})]}),(0,j.jsxs)(`div`,{style:{display:`flex`,alignItems:`center`,gap:`16px`},children:[(0,j.jsxs)(`button`,{onClick:S,style:{background:`none`,border:`none`,color:`var(--gold)`,fontWeight:700,cursor:`pointer`,fontSize:`13px`,display:`flex`,alignItems:`center`,gap:`6px`},children:[(0,j.jsx)(g,{size:15}),` Print / PDF`]}),(0,j.jsxs)(`button`,{onClick:C,style:{background:`none`,border:`none`,color:`var(--gold)`,fontWeight:700,cursor:`pointer`,fontSize:`13px`,display:`flex`,alignItems:`center`,gap:`6px`},children:[(0,j.jsx)(h,{size:15}),` Export CSV`]}),w&&(0,j.jsxs)(`button`,{onClick:w,style:{background:`none`,border:`none`,color:`var(--gold)`,fontWeight:700,cursor:`pointer`,fontSize:`13px`,display:`flex`,alignItems:`center`,gap:`6px`},children:[(0,j.jsx)(h,{size:15}),` Export Excel`]})]})]})},N={exportPL:e=>{let t=[`Section`,`Category / Details`,`Amount (₹)`],n=[[`REVENUE`,`POS Sales Taxable`,e.revenue.pos_sales_taxable],[`REVENUE`,`POS Sales GST`,e.revenue.pos_sales_gst],[`REVENUE`,`POS Sales Gross`,e.revenue.pos_sales_gross],[`REVENUE`,`Online Sales`,e.revenue.online_sales],[`REVENUE`,`Less: Credit Notes (Deducted)`,`-${e.revenue.credit_notes_deducted}`],[`REVENUE`,`Net Revenue`,e.revenue.net_revenue],[`COST OF GOODS SOLD (COGS)`,`Purchases Taxable`,e.cogs.purchases_taxable],[`COST OF GOODS SOLD (COGS)`,`Purchases GST`,e.cogs.purchases_gst],[`COST OF GOODS SOLD (COGS)`,`Purchases Gross`,e.cogs.purchases_gross],[`COST OF GOODS SOLD (COGS)`,`Less: Debit Notes (Deducted)`,`-${e.cogs.debit_notes_deducted}`],[`COST OF GOODS SOLD (COGS)`,`Net COGS`,e.cogs.net_cogs],[`MARGINS`,`Gross Profit`,e.gross_profit],[`MARGINS`,`Gross Margin (%)`,e.gross_margin_pct],[`OPERATING EXPENSES`,`Total Expenses`,e.expenses.total],...e.expenses.by_category.map(e=>[`OPERATING EXPENSES`,`Category: ${e.category}`,e.amount]),[`NET PROFIT STATEMENT`,`Net Profit`,e.net_profit],[`NET PROFIT STATEMENT`,`Net Margin (%)`,e.net_margin_pct],[`NET PROFIT STATEMENT`,`Is Profitable`,e.is_profitable?`YES`:`NO`]];T(`svindo_profit_loss_${e.period.from}_to_${e.period.to}.csv`,E(t,n))},exportMonthly:e=>{let t=[`Month`,`Sales (₹)`,`Purchases (₹)`,`Expenses (₹)`,`Gross Profit (₹)`,`Net Profit (₹)`],n=e.months.map(e=>[e.month_name,e.sales,e.purchases,e.expenses,e.gross_profit,e.net_profit]);n.push([`ANNUAL TOTALS`,e.annual_totals.sales,e.annual_totals.purchases,e.annual_totals.expenses,``,e.annual_totals.net_profit]),T(`svindo_monthly_summary_${e.year}.csv`,E(t,n))},exportReceivables:e=>{let t=[`Customer Name`,`Company Name`,`Contact`,`GSTIN`,`Balance (₹)`,`Oldest Due Date`,`Days Overdue`,`Status`],n=e.customers.map(e=>[e.name,e.company_name||`—`,e.contact||`—`,e.gst_number||`—`,e.balance,e.oldest_due_date||`—`,e.days_overdue||0,e.is_overdue?`OVERDUE`:`DUE`]);T(`svindo_receivables_${new Date().toISOString().split(`T`)[0]}.csv`,E(t,n))},exportPayables:e=>{let t=[`Supplier Name`,`Company Name`,`Contact`,`GSTIN`,`Balance (₹)`,`Oldest Due Date`,`Days Overdue`,`Status`],n=e.suppliers.map(e=>[e.name,e.company_name||`—`,e.contact||`—`,e.gst||`—`,e.balance,e.oldest_due_date||`—`,e.days_overdue||0,e.is_overdue?`OVERDUE`:`DUE`]);T(`svindo_payables_${new Date().toISOString().split(`T`)[0]}.csv`,E(t,n))},exportStockValuation:e=>{let t=[`Product Name`,`HSN Code`,`Category`,`Unit`,`Stock Qty`,`Cost Price (₹)`,`Stock Value (₹)`,`Low Stock Alert`],n=e.products.map(e=>[e.name,e.hsn||`—`,e.category||`—`,e.unit||`—`,e.stock_qty,e.purchase_price,e.stock_value,e.is_low_stock?`YES`:`NO`]);T(`svindo_stock_valuation_${new Date().toISOString().split(`T`)[0]}.csv`,E(t,n))},exportITC:e=>{let t=[`Category Block`,`Taxable Value (₹)`,`CGST (₹)`,`SGST (₹)`,`Total GST/ITC (₹)`],n=[[`OUTPUT TAX (Sales)`,e.output_tax.taxable_value,e.output_tax.cgst,e.output_tax.sgst,e.output_tax.total_gst],[`INPUT TAX CREDIT (Purchases)`,e.input_tax_credit.taxable_value,e.input_tax_credit.cgst,e.input_tax_credit.sgst,e.input_tax_credit.total_itc],[`NET POSITION`,`—`,`—`,`—`,e.net_gst_payable]];n.push([]),n.push([`HSN SUMMARY REPORT`]),n.push([`HSN`,`Unit`,`Quantity`,`Taxable Value (₹)`,`GST Amount (₹)`,`Total Value (₹)`]),e.hsn_summary.forEach(e=>{n.push([e.hsn,e.unit||`—`,e.quantity,e.taxable_value,e.gst_amount,e.total_value])}),T(`svindo_itc_summary_${e.period.from}_to_${e.period.to}.csv`,E(t,n))},exportGSTR1:(e,t)=>{let n=[],r=[],i=`svindo_gstr1_${t}_${e.period.from}_to_${e.period.to}.csv`;t===`b2b`?(n=[`Invoice Number`,`Invoice Date`,`Customer Name`,`GSTIN`,`Place of Supply`,`Taxable Value (₹)`,`CGST (₹)`,`SGST (₹)`,`IGST (₹)`,`Total GST (₹)`,`Invoice Value (₹)`,`RCM`,`Supply Type`],r=e.table_4a_b2b.invoices.map(e=>[e.invoice_number,e.invoice_date,e.customer_name,e.customer_gstin||`—`,e.place_of_supply,e.taxable_value,e.cgst,e.sgst,e.igst,e.total_gst,e.invoice_value,e.reverse_charge?`YES`:`NO`,e.supply_type])):t===`b2cl`?(n=[`Invoice Number`,`Invoice Date`,`Customer Name`,`Place of Supply`,`Taxable Value (₹)`,`CGST (₹)`,`SGST (₹)`,`IGST (₹)`,`Total GST (₹)`,`Invoice Value (₹)`],r=e.table_5a_b2c_large.invoices.map(e=>[e.invoice_number,e.invoice_date,e.customer_name,e.place_of_supply,e.taxable_value,e.cgst,e.sgst,e.igst,e.total_gst,e.invoice_value])):t===`b2cs`?(n=[`State`,`Taxable Value (₹)`,`CGST (₹)`,`SGST (₹)`,`IGST (₹)`,`Total GST (₹)`],r=e.table_7_b2c_small.by_state.map(e=>[e.state,e.taxable_value,e.cgst,e.sgst,e.igst,e.total_gst])):t===`cdnr`?(n=[`Note Type`,`Note Number`,`Note Date`,`Original Invoice`,`Customer Name`,`GSTIN`,`Taxable Value (₹)`,`Total GST (₹)`,`Note Value (₹)`],r=e.table_9b_credit_debit_notes.notes.map(e=>[e.note_type,e.note_number,e.note_date,e.original_invoice_number,e.customer_name,e.customer_gstin||`—`,e.taxable_value,e.total_gst,e.note_value])):t===`hsn`&&(n=[`HSN`,`UQC`,`Total Quantity`,`Taxable Value (₹)`,`GST Amount (₹)`,`Total Value (₹)`],r=e.table_12_hsn_summary.rows.map(e=>[e.hsn,e.uqc||`—`,e.total_qty,e.taxable_value,e.gst_amount,e.total_value])),T(i,E(n,r))},exportGSTR3B:e=>{let t=[`Table / Section`,`Details / Supply Type`,`Taxable Value (₹)`,`IGST (₹)`,`CGST (₹)`,`SGST (₹)`,`Total Tax (₹)`],n=[[`Table 3.1(a) Outward Taxable`,`Outward supplies (other than zero, nil, exempt)`,e.table_3_1.a_outward_taxable.taxable_value,e.table_3_1.a_outward_taxable.igst,e.table_3_1.a_outward_taxable.cgst,e.table_3_1.a_outward_taxable.sgst,e.table_3_1.a_outward_taxable.total_gst],[`Table 3.1(b) Zero Rated`,`Outward supplies (zero rated)`,e.table_3_1.b_zero_rated.taxable_value,e.table_3_1.b_zero_rated.igst,e.table_3_1.b_zero_rated.cgst,e.table_3_1.b_zero_rated.sgst,e.table_3_1.b_zero_rated.total_gst],[`Table 3.1(c) Nil/Exempt`,`Other outward supplies (nil/exempt)`,e.table_3_1.c_exempt_nil.taxable_value,e.table_3_1.c_exempt_nil.igst,e.table_3_1.c_exempt_nil.cgst,e.table_3_1.c_exempt_nil.sgst,e.table_3_1.c_exempt_nil.total_gst],[`Table 3.1(d) RCM Inward`,`Inward supplies liable to reverse charge`,e.table_3_1.d_rcm_inward.taxable_value,e.table_3_1.d_rcm_inward.igst,e.table_3_1.d_rcm_inward.cgst,e.table_3_1.d_rcm_inward.sgst,e.table_3_1.d_rcm_inward.total_gst],[`Table 3.1(e) Non-GST Outward`,`Non-GST outward supplies`,e.table_3_1.e_non_gst_outward.taxable_value,e.table_3_1.e_non_gst_outward.igst,e.table_3_1.e_non_gst_outward.cgst,e.table_3_1.e_non_gst_outward.sgst,e.table_3_1.e_non_gst_outward.total_gst],[``,``,``,``,``,``,``],[`Table 4 Eligible ITC`,`ITC Available: (1) RCM Inward`,`—`,e.table_4.a_itc_available[`3_rcm_inward`].igst,e.table_4.a_itc_available[`3_rcm_inward`].cgst,e.table_4.a_itc_available[`3_rcm_inward`].sgst,e.table_4.a_itc_available[`3_rcm_inward`].total],[`Table 4 Eligible ITC`,`ITC Available: (2) All Other ITC`,`—`,e.table_4.a_itc_available[`5_all_other_itc`].igst,e.table_4.a_itc_available[`5_all_other_itc`].cgst,e.table_4.a_itc_available[`5_all_other_itc`].sgst,e.table_4.a_itc_available[`5_all_other_itc`].total],[`Table 4 Eligible ITC`,`Net ITC Available`,`—`,e.table_4.c_net_itc.igst,e.table_4.c_net_itc.cgst,e.table_4.c_net_itc.sgst,e.table_4.c_net_itc.total],[``,``,``,``,``,``,``],[`Table 6 Tax Liabilities`,`Total tax liabilities payable`,`—`,e.table_6.liabilities.igst,e.table_6.liabilities.cgst,e.table_6.liabilities.sgst,``],[`Table 6 Tax Offsets`,`IGST ITC Utilized`,`—`,e.table_6.offsets.igst_itc_utilization.used_for_igst,e.table_6.offsets.igst_itc_utilization.used_for_cgst,e.table_6.offsets.igst_itc_utilization.used_for_sgst,``],[`Table 6 Tax Offsets`,`CGST ITC Utilized`,`—`,e.table_6.offsets.cgst_itc_utilization.used_for_igst,e.table_6.offsets.cgst_itc_utilization.used_for_cgst,`0.00`,``],[`Table 6 Tax Offsets`,`SGST ITC Utilized`,`—`,e.table_6.offsets.sgst_itc_utilization.used_for_igst,`0.00`,e.table_6.offsets.sgst_itc_utilization.used_for_sgst,``],[`Table 6 Cash Payment`,`Net cash tax payable`,`—`,e.table_6.cash_payment.igst,e.table_6.cash_payment.cgst,e.table_6.cash_payment.sgst,e.table_6.cash_payment.total]];T(`svindo_gstr3b_${e.period.from}_to_${e.period.to}.csv`,E(t,n))},exportRawMaterialStockValuation:e=>{let t=[`Material Name`,`HSN Code`,`Category`,`Unit`,`Stock Qty`,`Cost Price (₹)`,`Stock Value (₹)`,`Low Stock Alert`],n=e.materials.map(e=>[e.name,e.hsn||`—`,e.category||`—`,e.unit||`—`,e.stock_qty,e.purchase_price,e.stock_value,e.is_low_stock?`YES`:`NO`]);T(`svindo_raw_material_stock_${new Date().toISOString().split(`T`)[0]}.csv`,E(t,n))},exportRawMaterialConsumption:e=>{let t=[`Material Name`,`Category`,`Unit`,`Consumed Qty`,`Consumed Value (₹)`,`Wasted Qty`,`Wasted Value (₹)`,`ITC Reversal at Risk (₹)`],n=e.materials.map(e=>[e.name,e.category||`—`,e.unit||`—`,e.consumed_qty,e.consumed_value,e.wasted_qty,e.wasted_value,e.itc_reversal_at_risk]);T(`svindo_raw_material_consumption_${e.period.from}_to_${e.period.to}.csv`,E(t,n))}};v();var P=(e,t=!1)=>{let n=typeof e==`string`?parseFloat(e):e;if(isNaN(n))return`₹0.00`;let r=Math.abs(n).toLocaleString(`en-IN`,{minimumFractionDigits:2,maximumFractionDigits:2});return t&&n<0?`<span style="color: #ef4444;">(₹${r})</span>`:n<0?`-₹${r}`:`₹${r}`},F=e=>{if(!e)return`—`;try{return new Date(e).toLocaleDateString(`en-IN`,{day:`2-digit`,month:`short`,year:`numeric`})}catch{return e}};function I(e,t,n,r){let i=t?.company_name||t?.name||`PrintAway Partner Store`,a=t?.address?`${t.address}, ${t.city||``}`:``,o=t?.gstin?`GSTIN: ${t.gstin}`:``,s=t?.phone?`Phone: ${t.phone}`:``;return`
    <!DOCTYPE html>
    <html>
      <head>
        <meta charset="utf-8">
        <title>${e}</title>
        <link href="https://fonts.googleapis.com/css2?family=Outfit:wght@300;400;500;600;700;800&display=swap" rel="stylesheet">
        <style>
          body {
            font-family: 'Outfit', -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif;
            color: #111827;
            margin: 0;
            padding: 0;
            background-color: #ffffff;
            line-height: 1.5;
            -webkit-print-color-adjust: exact;
            print-color-adjust: exact;
          }
          .container {
            padding: 20px;
            max-width: 800px;
            margin: 0 auto;
          }
          .header {
            display: flex;
            justify-content: space-between;
            align-items: flex-start;
            border-bottom: 2px solid #e5e7eb;
            padding-bottom: 16px;
            margin-bottom: 24px;
          }
          .company-name {
            font-size: 20px;
            font-weight: 800;
            color: #111827;
            text-transform: uppercase;
            margin: 0 0 4px 0;
          }
          .company-details {
            font-size: 11px;
            color: #4b5563;
            margin: 2px 0;
          }
          .report-title-container {
            text-align: right;
          }
          .report-title {
            font-size: 16px;
            font-weight: 800;
            color: #f59e0b;
            text-transform: uppercase;
            margin: 0 0 4px 0;
            letter-spacing: 0.05em;
          }
          .report-subtitle {
            font-size: 11px;
            color: #6b7280;
            margin: 0;
          }
          .kpi-grid {
            display: flex;
            justify-content: space-between;
            gap: 12px;
            margin-bottom: 24px;
            flex-wrap: wrap;
          }
          .kpi-card {
            border: 1px solid #e5e7eb;
            background-color: #f9fafb;
            padding: 12px;
            border-radius: 8px;
            text-align: center;
            flex: 1;
            min-width: 140px;
          }
          .kpi-label {
            font-size: 10px;
            color: #6b7280;
            text-transform: uppercase;
            font-weight: 600;
            display: block;
            margin-bottom: 4px;
          }
          .kpi-value {
            font-size: 16px;
            font-weight: 700;
            color: #111827;
            display: block;
          }
          .kpi-sub {
            font-size: 9px;
            color: #9ca3af;
            display: block;
            margin-top: 2px;
          }
          .section-title {
            font-size: 12px;
            font-weight: 800;
            color: #111827;
            text-transform: uppercase;
            border-bottom: 1.5px solid #111827;
            padding-bottom: 4px;
            margin: 20px 0 10px 0;
          }
          table {
            width: 100%;
            border-collapse: collapse;
            font-size: 11px;
            margin-bottom: 20px;
          }
          th {
            background-color: #f3f4f6;
            color: #374151;
            font-weight: 700;
            font-size: 9.5px;
            text-transform: uppercase;
            padding: 8px 10px;
            border-bottom: 1.5px solid #d1d5db;
            text-align: left;
          }
          td {
            padding: 8px 10px;
            border-bottom: 1px solid #e5e7eb;
            color: #374151;
          }
          .text-right {
            text-align: right;
          }
          .text-center {
            text-align: center;
          }
          .font-semibold {
            font-weight: 600;
          }
          .font-bold {
            font-weight: 700;
          }
          .text-gold {
            color: #f59e0b;
          }
          .text-danger {
            color: #ef4444;
          }
          .text-success {
            color: #10b981;
          }
          .bg-light {
            background-color: #f9fafb;
          }
          .border-top-dashed {
            border-top: 1px dashed #d1d5db;
          }
          .formula-bar {
            background-color: #f9fafb;
            border: 1px solid #e5e7eb;
            padding: 10px 12px;
            border-radius: 6px;
            font-size: 11px;
            margin-bottom: 20px;
          }
          tr {
            page-break-inside: avoid;
          }
          @media print {
            body {
              background: #ffffff;
            }
            .container {
              padding: 0;
            }
          }
        </style>
      </head>
      <body>
        <div class="container">
          <div class="header">
            <div>
              <div class="company-name">${i}</div>
              ${a?`<div class="company-details">${a}</div>`:``}
              ${s?`<div class="company-details">${s}</div>`:``}
            </div>
            <div class="report-title-container">
              <div class="report-title">${e}</div>
              <div class="report-subtitle">${n}</div>
              ${o?`<div class="report-subtitle" style="font-family: monospace; font-weight: 600; margin-top: 4px;">${o}</div>`:``}
            </div>
          </div>
          ${r}
        </div>
      </body>
    </html>
  `}function te(e,t){let n=parseFloat(e.net_profit);return I(`Profit & Loss Statement`,t,`Period: ${e.period.from} to ${e.period.to}`,`
    ${`
    <div class="kpi-grid">
      <div class="kpi-card">
        <span class="kpi-label">Net Profit</span>
        <strong class="kpi-value ${n>=0?`text-success`:`text-danger`}">
          ${P(n,!0)}
        </strong>
        <span class="kpi-sub">Final earnings</span>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">Net Revenue</span>
        <strong class="kpi-value">
          ${P(e.revenue.net_revenue)}
        </strong>
        <span class="kpi-sub">Total gross sales minus credits</span>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">Net Margin</span>
        <strong class="kpi-value">${e.net_margin_pct}%</strong>
        <span class="kpi-sub">Net profitability ratio</span>
      </div>
    </div>
  `}
    
    <div style="display: flex; gap: 24px; flex-wrap: wrap; margin-bottom: 20px;">
      <div style="flex: 1; min-width: 280px;">
        <div class="section-title">Revenue</div>
        <table style="margin-bottom: 12px;">
          <tr>
            <td>POS Sales (Taxable)</td>
            <td class="text-right">${P(e.revenue.pos_sales_taxable)}</td>
          </tr>
          <tr>
            <td>POS Sales GST</td>
            <td class="text-right">${P(e.revenue.pos_sales_gst)}</td>
          </tr>
          <tr>
            <td>Online Sales</td>
            <td class="text-right">${P(e.revenue.online_sales)}</td>
          </tr>
          <tr>
            <td>Less: Credit Notes</td>
            <td class="text-right text-danger">${P(e.revenue.credit_notes_deducted,!0)}</td>
          </tr>
          <tr class="font-bold bg-light">
            <td>Net Revenue</td>
            <td class="text-right">${P(e.revenue.net_revenue)}</td>
          </tr>
        </table>

        <div class="section-title">Cost of Goods Sold (COGS)</div>
        <table>
          <tr>
            <td>Purchases (Taxable)</td>
            <td class="text-right">${P(e.cogs.purchases_taxable)}</td>
          </tr>
          <tr>
            <td>Purchases GST</td>
            <td class="text-right">${P(e.cogs.purchases_gst)}</td>
          </tr>
          <tr>
            <td>Less: Debit Notes</td>
            <td class="text-right text-danger">${P(e.cogs.debit_notes_deducted,!0)}</td>
          </tr>
          <tr class="font-bold bg-light">
            <td>Net COGS</td>
            <td class="text-right">${P(e.cogs.net_cogs)}</td>
          </tr>
        </table>
      </div>

      <div style="flex: 1; min-width: 280px;">
        <div class="section-title">Operating Expenses</div>
        <table style="margin-bottom: 12px;">
          ${e.expenses.by_category.length===0?`
            <tr>
              <td colspan="2" class="text-center" style="color: #9ca3af;">No recorded expenses in this period.</td>
            </tr>
          `:e.expenses.by_category.map(e=>`
            <tr>
              <td style="text-transform: capitalize;">${e.category}</td>
              <td class="text-right">${P(e.amount)}</td>
            </tr>
          `).join(``)}
          <tr class="font-bold bg-light">
            <td>Total Expenses</td>
            <td class="text-right">${P(e.expenses.total)}</td>
          </tr>
        </table>

        <div class="section-title">Margins & Profitability</div>
        <table>
          <tr>
            <td class="font-semibold">Gross Profit</td>
            <td class="text-right font-bold">${P(e.gross_profit)}</td>
          </tr>
          <tr>
            <td>Gross Margin (%)</td>
            <td class="text-right">${e.gross_margin_pct}%</td>
          </tr>
          <tr class="font-bold bg-light">
            <td class="font-bold">Net Profit / Loss</td>
            <td class="text-right font-bold ${n>=0?`text-success`:`text-danger`}">
              ${P(e.net_profit,!0)}
            </td>
          </tr>
          <tr>
            <td>Net Margin (%)</td>
            <td class="text-right font-semibold">${e.net_margin_pct}%</td>
          </tr>
        </table>
      </div>
    </div>
  `)}function ne(e,t){return I(`Monthly Summary Report`,t,`Calendar Year: ${e.year}`,`
    <div class="kpi-grid">
      <div class="kpi-card">
        <span class="kpi-label">Annual Sales</span>
        <strong class="kpi-value text-gold">${P(e.annual_totals.sales)}</strong>
        <span class="kpi-sub">Total sales in ${e.year}</span>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">Annual Purchases</span>
        <strong class="kpi-value">${P(e.annual_totals.purchases)}</strong>
        <span class="kpi-sub">Total COGS in ${e.year}</span>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">Annual Expenses</span>
        <strong class="kpi-value">${P(e.annual_totals.expenses)}</strong>
        <span class="kpi-sub">Operating spend in ${e.year}</span>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">Annual Net Profit</span>
        <strong class="kpi-value ${parseFloat(e.annual_totals.net_profit)>=0?`text-success`:`text-danger`}">
          ${P(e.annual_totals.net_profit,!0)}
        </strong>
        <span class="kpi-sub">Net earnings in ${e.year}</span>
      </div>
    </div>
  
    <div class="section-title">Monthly Summary Breakdown</div>
    <table>
      <thead>
        <tr>
          <th>Month</th>
          <th class="text-right">Sales</th>
          <th class="text-right">Purchases</th>
          <th class="text-right">Expenses</th>
          <th class="text-right">Gross Profit</th>
          <th class="text-right">Net Profit</th>
        </tr>
      </thead>
      <tbody>
        ${e.months.map(e=>`
    <tr>
      <td class="font-semibold">${e.month_name}</td>
      <td class="text-right">${P(e.sales)}</td>
      <td class="text-right">${P(e.purchases)}</td>
      <td class="text-right">${P(e.expenses)}</td>
      <td class="text-right">${P(e.gross_profit)}</td>
      <td class="text-right ${parseFloat(e.net_profit)>=0?`text-success`:`text-danger`}">
        ${P(e.net_profit,!0)}
      </td>
    </tr>
  `).join(``)}
        <tr class="font-bold bg-light">
          <td>Annual Totals</td>
          <td class="text-right">${P(e.annual_totals.sales)}</td>
          <td class="text-right">${P(e.annual_totals.purchases)}</td>
          <td class="text-right">${P(e.annual_totals.expenses)}</td>
          <td class="text-right">—</td>
          <td class="text-right ${parseFloat(e.annual_totals.net_profit)>=0?`text-success`:`text-danger`}">
            ${P(e.annual_totals.net_profit,!0)}
          </td>
        </tr>
      </tbody>
    </table>
  `)}function re(e,t,n){let r=n?e.customers.filter(e=>e.id===n):e.customers,i=n?r.reduce((e,t)=>e+(parseFloat(t.balance)||0),0):parseFloat(e.total_receivable)||0,a=r.length,o=r.filter(e=>e.is_overdue).length,s=`As of Date: ${new Date().toLocaleDateString(`en-IN`)}`,c=`
    <div class="kpi-grid">
      <div class="kpi-card">
        <span class="kpi-label">Total Receivables</span>
        <strong class="kpi-value text-gold">${P(i)}</strong>
        <span class="kpi-sub">Total credit sales outstanding</span>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">Customers Count</span>
        <strong class="kpi-value">${a}</strong>
        <span class="kpi-sub">With active balance</span>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">Overdue Accounts</span>
        <strong class="kpi-value ${o>0?`text-danger`:``}">${o}</strong>
        <span class="kpi-sub">Past payment due date</span>
      </div>
    </div>
  `,l=e.aging_summary&&!n?`
    <div class="section-title">Receivables Aging Summary</div>
    <div class="kpi-grid" style="margin-bottom: 24px;">
      <div class="kpi-card">
        <span class="kpi-label">Current</span>
        <strong class="kpi-value text-success" style="font-size: 13px;">${P(e.aging_summary.current)}</strong>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">1-30 Days</span>
        <strong class="kpi-value" style="font-size: 13px; color: #f59e0b;">${P(e.aging_summary.overdue_1_30)}</strong>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">31-60 Days</span>
        <strong class="kpi-value" style="font-size: 13px; color: #f97316;">${P(e.aging_summary.overdue_31_60)}</strong>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">61-90 Days</span>
        <strong class="kpi-value text-danger" style="font-size: 13px;">${P(e.aging_summary.overdue_61_90)}</strong>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">90+ Days</span>
        <strong class="kpi-value" style="font-size: 13px; color: #7f1d1d;">${P(e.aging_summary.overdue_90_plus)}</strong>
      </div>
    </div>
  `:``,u=r.map(e=>`
    <tr>
      <td>
        <div class="font-bold">${e.name}</div>
        ${e.company_name?`<div style="font-size: 10px; color: #6b7280;">${e.company_name}</div>`:``}
      </td>
      <td>${e.contact||`—`}</td>
      <td style="font-family: monospace;">${e.gst_number||`—`}</td>
      <td class="text-right font-semibold">${P(e.balance)}</td>
      <td class="text-center">${F(e.oldest_due_date||``)}</td>
      <td class="text-center">
        ${e.is_overdue?`<span class="text-danger font-semibold">Overdue (${e.days_overdue||0} days)</span>`:`<span class="text-success">Within Terms</span>`}
      </td>
    </tr>
  `).join(``),d=`
    <div class="section-title">Customer Balances</div>
    <table>
      <thead>
        <tr>
          <th>Customer / Company</th>
          <th>Contact</th>
          <th>GSTIN</th>
          <th class="text-right">Balance</th>
          <th class="text-center">Oldest Due Date</th>
          <th class="text-center">Status</th>
        </tr>
      </thead>
      <tbody>
        ${r.length===0?`
          <tr>
            <td colspan="6" class="text-center" style="padding: 24px; color: #9ca3af;">No receivable balances matching filter.</td>
          </tr>
        `:u}
      </tbody>
    </table>
  `;return I(`Receivables Summary Report`,t,s,c+l+d)}function ie(e,t,n){let r=n?e.suppliers.filter(e=>e.id===n):e.suppliers,i=n?r.reduce((e,t)=>e+(parseFloat(t.balance)||0),0):parseFloat(e.total_payable)||0,a=n?0:parseFloat(e.other_unpaid_expenses_total)||0,o=i+a,s=r.length,c=r.filter(e=>e.is_overdue).length,l=`As of Date: ${new Date().toLocaleDateString(`en-IN`)}`,u=`
    <div class="kpi-grid">
      <div class="kpi-card">
        <span class="kpi-label">Supplier Payables</span>
        <strong class="kpi-value text-gold">${P(i)}</strong>
        <span class="kpi-sub">Total credit purchases unpaid</span>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">Unpaid Expenses</span>
        <strong class="kpi-value">${P(a)}</strong>
        <span class="kpi-sub">Non-supplier pending expenses</span>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">Total Outstanding</span>
        <strong class="kpi-value text-gold">${P(o)}</strong>
        <span class="kpi-sub">Aggregate liability</span>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">Active Suppliers</span>
        <strong class="kpi-value">${s}</strong>
        <span class="kpi-sub">Accounts payable count</span>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">Overdue Suppliers</span>
        <strong class="kpi-value ${c>0?`text-danger`:``}">${c}</strong>
        <span class="kpi-sub">Past invoice due date</span>
      </div>
    </div>
  `,d=e.aging_summary&&!n?`
    <div class="section-title">Payables Aging Summary</div>
    <div class="kpi-grid" style="margin-bottom: 24px;">
      <div class="kpi-card">
        <span class="kpi-label">Current</span>
        <strong class="kpi-value text-success" style="font-size: 13px;">${P(e.aging_summary.current)}</strong>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">1-30 Days</span>
        <strong class="kpi-value" style="font-size: 13px; color: #f59e0b;">${P(e.aging_summary.overdue_1_30)}</strong>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">31-60 Days</span>
        <strong class="kpi-value" style="font-size: 13px; color: #f97316;">${P(e.aging_summary.overdue_31_60)}</strong>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">61-90 Days</span>
        <strong class="kpi-value text-danger" style="font-size: 13px;">${P(e.aging_summary.overdue_61_90)}</strong>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">90+ Days</span>
        <strong class="kpi-value" style="font-size: 13px; color: #7f1d1d;">${P(e.aging_summary.overdue_90_plus)}</strong>
      </div>
    </div>
  `:``,f=r.map(e=>`
    <tr>
      <td>
        <div class="font-bold">${e.name}</div>
        ${e.company_name?`<div style="font-size: 10px; color: #6b7280;">${e.company_name}</div>`:``}
      </td>
      <td>${e.contact||`—`}</td>
      <td style="font-family: monospace;">${e.gst||`—`}</td>
      <td class="text-right font-semibold">${P(e.balance)}</td>
      <td class="text-center">${F(e.oldest_due_date||``)}</td>
      <td class="text-center">
        ${e.is_overdue?`<span class="text-danger font-semibold">Overdue (${e.days_overdue||0} days)</span>`:`<span class="text-success">Within Terms</span>`}
      </td>
    </tr>
  `).join(``),p=`
    <div class="section-title">Supplier Balances</div>
    <table>
      <thead>
        <tr>
          <th>Supplier / Company</th>
          <th>Contact</th>
          <th>GSTIN</th>
          <th class="text-right">Balance</th>
          <th class="text-center">Oldest Due Date</th>
          <th class="text-center">Status</th>
        </tr>
      </thead>
      <tbody>
        ${r.length===0?`
          <tr>
            <td colspan="6" class="text-center" style="padding: 24px; color: #9ca3af;">No payable balances matching filter.</td>
          </tr>
        `:f}
      </tbody>
    </table>
  `;return I(`Payables Summary Report`,t,l,u+d+p)}function ae(e,t){let n=`Generated Date: ${new Date().toLocaleDateString(`en-IN`)}`,r=0,i=0;e.products.forEach(e=>{e.is_low_stock&&r++,e.days_since_last_sale!==null&&e.days_since_last_sale>90&&i++});let a=`
    <div class="kpi-grid">
      <div class="kpi-card">
        <span class="kpi-label">Total Valuation (Cost)</span>
        <strong class="kpi-value text-gold">${P(e.total_stock_value)}</strong>
        <span class="kpi-sub">Basis: FEFO / Replacement Cost</span>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">Total Items in Stock</span>
        <strong class="kpi-value">${e.total_items_in_stock.toLocaleString(`en-IN`)}</strong>
        <span class="kpi-sub">Across all tracked products</span>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">Low Stock Items</span>
        <strong class="kpi-value ${r>0?`text-danger`:``}">${r}</strong>
        <span class="kpi-sub">Below reorder limits</span>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">Slow Moving Items</span>
        <strong class="kpi-value ${i>0?`text-gold`:``}">${i}</strong>
        <span class="kpi-sub">No sales in 90+ days</span>
      </div>
    </div>
  `,o=e.category_summary.map(e=>`
    <tr>
      <td class="font-bold">${e.category||`Uncategorized`}</td>
      <td class="text-center">${e.product_count}</td>
      <td class="text-right">${e.total_qty.toLocaleString(`en-IN`)}</td>
      <td class="text-right font-semibold">${P(e.total_value)}</td>
    </tr>
  `).join(``),s=`
    <div class="section-title">Stock Valuation by Category</div>
    <table style="margin-bottom: 28px;">
      <thead>
        <tr>
          <th>Category Name</th>
          <th class="text-center">Product Count</th>
          <th class="text-right">Total Quantity</th>
          <th class="text-right">Total Stock Value</th>
        </tr>
      </thead>
      <tbody>
        ${e.category_summary.length===0?`
          <tr>
            <td colspan="4" class="text-center" style="padding: 16px; color: #9ca3af;">No category data available.</td>
          </tr>
        `:o}
      </tbody>
    </table>
  `,c=e.products.map(e=>{let t=typeof e.sales_velocity==`number`?e.sales_velocity:parseFloat(e.sales_velocity||`0`)||0,n=t>0?Math.round(e.stock_qty/t):null,r=e.days_since_last_sale!==null&&e.days_since_last_sale>90,i=`<span class="text-success font-semibold">Healthy</span>`;return e.is_low_stock&&r?i=`<span class="text-danger font-bold">LOW STOCK / SLOW</span>`:e.is_low_stock?i=`<span class="text-danger font-bold">LOW STOCK</span>`:r&&(i=`<span style="color: #b45309; font-weight: 700;">SLOW MOVING</span>`),`
      <tr>
        <td>
          <div class="font-bold">${e.name}</div>
          ${e.hsn?`<div style="font-size: 9px; color: #6b7280;">HSN: ${e.hsn}</div>`:``}
        </td>
        <td>${e.category||`—`}</td>
        <td class="text-right font-semibold ${e.is_low_stock?`text-danger`:``}">${e.stock_qty.toLocaleString(`en-IN`)}</td>
        <td class="text-right">${P(e.purchase_price)}</td>
        <td class="text-right font-bold text-gold">${P(e.stock_value)}</td>
        <td class="text-center">${n===null?`No Sales`:`${n} Days`}</td>
        <td class="text-center" style="font-size: 9.5px;">${i}</td>
      </tr>
    `}).join(``),l=`
    <div class="section-title">Detailed Product Stock Valuation</div>
    <table>
      <thead>
        <tr>
          <th>Product / HSN</th>
          <th>Category</th>
          <th class="text-right">Stock Qty</th>
          <th class="text-right">Cost / Unit</th>
          <th class="text-right">Stock Value</th>
          <th class="text-center">Days of Stock</th>
          <th class="text-center">Status</th>
        </tr>
      </thead>
      <tbody>
        ${e.products.length===0?`
          <tr>
            <td colspan="7" class="text-center" style="padding: 24px; color: #9ca3af;">No products in stock.</td>
          </tr>
        `:c}
      </tbody>
    </table>
  `;return I(`Inventory Stock Valuation Report`,t,n,a+`
    <div class="formula-bar" style="border-left: 4px solid #f59e0b; margin-bottom: 24px;">
      <strong>Cost Disclosure Basis:</strong> Valuation is calculated using <strong>Batch FEFO (First Expired First Out) Cost</strong> based on receipt batches. Disclosed Replacement Cost matches current replacement/purchasing cost basis where batches are not tracked.
    </div>
  `+s+l)}function oe(e,t){let n=`Period: ${e.period.from} to ${e.period.to}`,r=parseFloat(e.net_gst_payable)||0,i=`
    <div class="kpi-grid">
      <div class="kpi-card">
        <span class="kpi-label">Net GST Position</span>
        <strong class="kpi-value ${r>0?`text-gold`:`text-success`}">
          ${P(r)}
        </strong>
        <span class="kpi-sub">
          ${r>0?`Tax Payable to Government`:`ITC Carry-forward Balance`}
        </span>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">Total Output Liability</span>
        <strong class="kpi-value">${P(e.output_tax.total_gst)}</strong>
        <span class="kpi-sub">Tax collected on sales</span>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">Total Input Credit (ITC)</span>
        <strong class="kpi-value text-success">${P(e.input_tax_credit.total_itc)}</strong>
        <span class="kpi-sub">Tax paid on purchases</span>
      </div>
    </div>
  `,a=`
    <div class="formula-bar">
      <strong>Net Position Calculation:</strong> Output GST (${P(e.output_tax.total_gst)}) − Input ITC (${P(e.input_tax_credit.total_itc)}) = 
      <strong class="${r>0?`text-gold`:`text-success`}">${P(r)}</strong>
    </div>
  `,o=`
    <div style="display: flex; gap: 24px; flex-wrap: wrap; margin-bottom: 24px;">
      <div style="flex: 1; min-width: 280px;">
        <div class="section-title">Output Tax (On Sales)</div>
        <table>
          <tr>
            <td>Taxable Sales Value</td>
            <td class="text-right font-semibold">${P(e.output_tax.taxable_value)}</td>
          </tr>
          <tr>
            <td>CGST</td>
            <td class="text-right">${P(e.output_tax.cgst)}</td>
          </tr>
          <tr>
            <td>SGST</td>
            <td class="text-right">${P(e.output_tax.sgst)}</td>
          </tr>
          <tr>
            <td>IGST (Integrated GST)</td>
            <td class="text-right">${P(e.output_tax.igst||`0.00`)}</td>
          </tr>
          <tr class="font-bold bg-light">
            <td>Total Output Liability</td>
            <td class="text-right">${P(e.output_tax.total_gst)}</td>
          </tr>
        </table>
      </div>

      <div style="flex: 1; min-width: 280px;">
        <div class="section-title">Input Tax Credit (On Purchases & Inward Services)</div>
        <table>
          <tr>
            <td>Taxable Purchases & Inward Services</td>
            <td class="text-right font-semibold">${P(e.input_tax_credit.taxable_value)}</td>
          </tr>
          <tr>
            <td>CGST Credit</td>
            <td class="text-right">${P(e.input_tax_credit.cgst)}</td>
          </tr>
          <tr>
            <td>SGST Credit</td>
            <td class="text-right">${P(e.input_tax_credit.sgst)}</td>
          </tr>
          <tr>
            <td>IGST Credit</td>
            <td class="text-right">${P(e.input_tax_credit.igst||`0.00`)}</td>
          </tr>
          ${e.input_tax_credit.payment_gateway_itc&&Number(e.input_tax_credit.payment_gateway_itc.gst_amount)>0?`
          <tr style="font-size: 11px; color: #555;">
            <td>↳ Incl. PG MDR Charges (SAC 997159)</td>
            <td class="text-right">${P(e.input_tax_credit.payment_gateway_itc.gst_amount)}</td>
          </tr>`:``}
          ${e.input_tax_credit.wallet_recharge_itc&&Number(e.input_tax_credit.wallet_recharge_itc.gst_amount)>0?`
          <tr style="font-size: 11px; color: #555;">
            <td>↳ Incl. Delivery Wallet Recharge ITC</td>
            <td class="text-right">${P(e.input_tax_credit.wallet_recharge_itc.gst_amount)}</td>
          </tr>`:``}
          <tr class="font-bold bg-light">
            <td>Total Input Credit (ITC)</td>
            <td class="text-right text-success">${P(e.input_tax_credit.total_itc)}</td>
          </tr>
        </table>
      </div>
    </div>
  `,s=e.hsn_summary.map(e=>`
    <tr>
      <td style="font-family: monospace; font-weight: 700;">${e.hsn}</td>
      <td class="text-center">${e.unit||`—`}</td>
      <td class="text-right">${e.quantity}</td>
      <td class="text-right">${P(e.taxable_value)}</td>
      <td class="text-right">${P(e.gst_amount)}</td>
      <td class="text-right font-bold">${P(e.total_value)}</td>
    </tr>
  `).join(``),c=`
    <div class="section-title">HSN Summary Details</div>
    <table>
      <thead>
        <tr>
          <th>HSN</th>
          <th class="text-center">Unit</th>
          <th class="text-right">Total Qty</th>
          <th class="text-right">Taxable Value</th>
          <th class="text-right">GST Amount</th>
          <th class="text-right">Total Value</th>
        </tr>
      </thead>
      <tbody>
        ${e.hsn_summary.length===0?`
          <tr>
            <td colspan="6" class="text-center" style="padding: 16px; color: #9ca3af;">No recorded HSN item summaries.</td>
          </tr>
        `:s}
      </tbody>
    </table>
  `;return I(`ITC Summary Statement`,t,n,i+a+o+c)}function se(e,t){let n=`Period: ${e.period.month_year||`${e.period.from} to ${e.period.to}`}`,r=`
    <div style="display: flex; gap: 40px; margin-bottom: 24px; border-bottom: 1px solid #e5e7eb; padding-bottom: 16px;">
      <div>
        <span style="font-size: 10px; color: #6b7280; text-transform: uppercase; display: block;">Taxpayer GSTIN</span>
        <strong style="font-size: 13px; font-family: monospace;">${e.company.gstin||`Not GST Registered`}</strong>
      </div>
      <div>
        <span style="font-size: 10px; color: #6b7280; text-transform: uppercase; display: block;">Place of Supply (POS)</span>
        <strong style="font-size: 13px;">${e.company.state||`—`}</strong>
      </div>
      <div>
        <span style="font-size: 10px; color: #6b7280; text-transform: uppercase; display: block;">Return Period</span>
        <strong style="font-size: 13px;">${e.period.month_year||`${e.period.from} to ${e.period.to}`}</strong>
      </div>
    </div>
  `,i=`
    <div class="kpi-grid">
      <div class="kpi-card">
        <span class="kpi-label">Total Invoices</span>
        <strong class="kpi-value">${e.summary.total_invoices}</strong>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">Taxable Sales Value</span>
        <strong class="kpi-value">${P(e.summary.total_taxable_value)}</strong>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">Total GST Collected</span>
        <strong class="kpi-value text-gold">${P(e.summary.total_gst)}</strong>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">Invoice Gross Value</span>
        <strong class="kpi-value">${P(e.summary.total_invoice_value)}</strong>
      </div>
    </div>
  `,a=e.table_4a_b2b.invoices.reduce((e,t)=>({taxable_value:e.taxable_value+(parseFloat(t.taxable_value)||0),cgst:e.cgst+(parseFloat(t.cgst)||0),sgst:e.sgst+(parseFloat(t.sgst)||0),igst:e.igst+(parseFloat(t.igst)||0),invoice_value:e.invoice_value+(parseFloat(t.invoice_value)||0)}),{taxable_value:0,cgst:0,sgst:0,igst:0,invoice_value:0}),o=e.table_4a_b2b.invoices.map(e=>`
    <tr>
      <td class="font-bold">${e.invoice_number}</td>
      <td>${e.invoice_date}</td>
      <td>${e.customer_name}</td>
      <td style="font-family: monospace;">${e.customer_gstin}</td>
      <td>${e.place_of_supply}</td>
      <td class="text-right">${P(e.taxable_value)}</td>
      <td class="text-right">${P(e.cgst)}</td>
      <td class="text-right">${P(e.sgst)}</td>
      <td class="text-right">${P(e.igst)}</td>
      <td class="text-right font-semibold">${P(e.invoice_value)}</td>
    </tr>
  `).join(``),s=`
    <div class="section-title">4A. B2B Invoices (Total Count: ${e.table_4a_b2b.totals.count||0})</div>
    <div style="font-size: 10px; color: #6b7280; margin-bottom: 8px;">${e.table_4a_b2b.description}</div>
    <table>
      <thead>
        <tr>
          <th>Inv Number</th>
          <th>Inv Date</th>
          <th>Recipient Name</th>
          <th>GSTIN</th>
          <th>POS</th>
          <th class="text-right">Taxable Value</th>
          <th class="text-right">CGST</th>
          <th class="text-right">SGST</th>
          <th class="text-right">IGST</th>
          <th class="text-right">Invoice Value</th>
        </tr>
      </thead>
      <tbody>
        ${e.table_4a_b2b.invoices.length===0?`
          <tr>
            <td colspan="10" class="text-center" style="padding: 16px; color: #9ca3af;">No B2B invoices recorded.</td>
          </tr>
        `:o}
        <tr class="font-bold bg-light">
          <td colspan="5">B2B Totals</td>
          <td class="text-right">${P(e.table_4a_b2b.totals.taxable_value||a.taxable_value)}</td>
          <td class="text-right">${P(e.table_4a_b2b.totals.cgst??a.cgst)}</td>
          <td class="text-right">${P(e.table_4a_b2b.totals.sgst??a.sgst)}</td>
          <td class="text-right">${P(e.table_4a_b2b.totals.igst??a.igst)}</td>
          <td class="text-right">${P(e.table_4a_b2b.totals.invoice_value??a.invoice_value)}</td>
        </tr>
      </tbody>
    </table>
  `,c=e.table_5a_b2c_large.invoices.reduce((e,t)=>({taxable_value:e.taxable_value+(parseFloat(t.taxable_value)||0),cgst:e.cgst+(parseFloat(t.cgst)||0),sgst:e.sgst+(parseFloat(t.sgst)||0),igst:e.igst+(parseFloat(t.igst)||0),invoice_value:e.invoice_value+(parseFloat(t.invoice_value)||0)}),{taxable_value:0,cgst:0,sgst:0,igst:0,invoice_value:0}),l=e.table_5a_b2c_large.invoices.map(e=>`
    <tr>
      <td class="font-bold">${e.invoice_number}</td>
      <td>${e.invoice_date}</td>
      <td>${e.customer_name}</td>
      <td>${e.place_of_supply}</td>
      <td class="text-right">${P(e.taxable_value)}</td>
      <td class="text-right">${P(e.cgst)}</td>
      <td class="text-right">${P(e.sgst)}</td>
      <td class="text-right">${P(e.igst)}</td>
      <td class="text-right font-semibold">${P(e.invoice_value)}</td>
    </tr>
  `).join(``),u=`
    <div class="section-title">5A. B2C Large Invoices (Total Count: ${e.table_5a_b2c_large.totals.count||0})</div>
    <div style="font-size: 10px; color: #6b7280; margin-bottom: 8px;">${e.table_5a_b2c_large.description}</div>
    <table>
      <thead>
        <tr>
          <th>Inv Number</th>
          <th>Inv Date</th>
          <th>Recipient Name</th>
          <th>POS</th>
          <th class="text-right">Taxable Value</th>
          <th class="text-right">CGST</th>
          <th class="text-right">SGST</th>
          <th class="text-right">IGST</th>
          <th class="text-right">Invoice Value</th>
        </tr>
      </thead>
      <tbody>
        ${e.table_5a_b2c_large.invoices.length===0?`
          <tr>
            <td colspan="9" class="text-center" style="padding: 16px; color: #9ca3af;">No large B2C invoices recorded.</td>
          </tr>
        `:l}
        <tr class="font-bold bg-light">
          <td colspan="4">B2C Large Totals</td>
          <td class="text-right">${P(e.table_5a_b2c_large.totals.taxable_value||c.taxable_value)}</td>
          <td class="text-right">${P(e.table_5a_b2c_large.totals.cgst??c.cgst)}</td>
          <td class="text-right">${P(e.table_5a_b2c_large.totals.sgst??c.sgst)}</td>
          <td class="text-right">${P(e.table_5a_b2c_large.totals.igst??c.igst)}</td>
          <td class="text-right">${P(e.table_5a_b2c_large.totals.invoice_value??c.invoice_value)}</td>
        </tr>
      </tbody>
    </table>
  `,d=e.table_7_b2c_small.by_state.reduce((e,t)=>({taxable_value:e.taxable_value+(parseFloat(t.taxable_value)||0),cgst:e.cgst+(parseFloat(t.cgst)||0),sgst:e.sgst+(parseFloat(t.sgst)||0),igst:e.igst+(parseFloat(t.igst)||0),total_gst:e.total_gst+(parseFloat(t.total_gst)||0)}),{taxable_value:0,cgst:0,sgst:0,igst:0,total_gst:0}),f=e.table_7_b2c_small.by_state.map(e=>`
    <tr>
      <td class="font-bold">${e.state}</td>
      <td class="text-right">${P(e.taxable_value)}</td>
      <td class="text-right">${P(e.cgst)}</td>
      <td class="text-right">${P(e.sgst)}</td>
      <td class="text-right">${P(e.igst)}</td>
      <td class="text-right text-gold font-bold">${P(e.total_gst)}</td>
    </tr>
  `).join(``),p=`
    <div class="section-title">7. B2C Small Invoices</div>
    <div style="font-size: 10px; color: #6b7280; margin-bottom: 8px;">${e.table_7_b2c_small.description}</div>
    <table>
      <thead>
        <tr>
          <th>Place of Supply (POS / State)</th>
          <th class="text-right">Taxable Value</th>
          <th class="text-right">CGST</th>
          <th class="text-right">SGST</th>
          <th class="text-right">IGST</th>
          <th class="text-right">Total GST</th>
        </tr>
      </thead>
      <tbody>
        ${e.table_7_b2c_small.by_state.length===0?`
          <tr>
            <td colspan="6" class="text-center" style="padding: 16px; color: #9ca3af;">No small B2C sales recorded.</td>
          </tr>
        `:f}
        <tr class="font-bold bg-light">
          <td>B2C Small Totals</td>
          <td class="text-right">${P(e.table_7_b2c_small.totals.taxable_value||d.taxable_value)}</td>
          <td class="text-right">${P(e.table_7_b2c_small.totals.cgst??d.cgst)}</td>
          <td class="text-right">${P(e.table_7_b2c_small.totals.sgst??d.sgst)}</td>
          <td class="text-right">${P(e.table_7_b2c_small.totals.igst??d.igst)}</td>
          <td class="text-right text-gold">${P(e.table_7_b2c_small.totals.total_gst||d.total_gst)}</td>
        </tr>
      </tbody>
    </table>
  `,m=e.table_9b_credit_debit_notes.notes.map(e=>`
    <tr>
      <td class="font-bold" style="text-transform: capitalize;">${e.note_type}</td>
      <td class="font-bold">${e.note_number}</td>
      <td>${e.note_date}</td>
      <td>${e.original_invoice_number}</td>
      <td>${e.customer_name}</td>
      <td style="font-family: monospace;">${e.customer_gstin||`—`}</td>
      <td class="text-right">${P(e.taxable_value)}</td>
      <td class="text-right">${P(e.total_gst)}</td>
      <td class="text-right text-gold font-bold">${P(e.note_value)}</td>
    </tr>
  `).join(``),h=`
    <div class="section-title">9B. Credit / Debit Notes (Total Count: ${e.table_9b_credit_debit_notes.count||0})</div>
    <div style="font-size: 10px; color: #6b7280; margin-bottom: 8px;">${e.table_9b_credit_debit_notes.description}</div>
    <table>
      <thead>
        <tr>
          <th>Note Type</th>
          <th>Note Number</th>
          <th>Note Date</th>
          <th>Original Invoice</th>
          <th>Customer Name</th>
          <th>GSTIN</th>
          <th class="text-right">Taxable Value</th>
          <th class="text-right">GST Amount</th>
          <th class="text-right">Total Note Value</th>
        </tr>
      </thead>
      <tbody>
        ${e.table_9b_credit_debit_notes.notes.length===0?`
          <tr>
            <td colspan="9" class="text-center" style="padding: 16px; color: #9ca3af;">No credit/debit notes recorded.</td>
          </tr>
        `:m}
      </tbody>
    </table>
  `,g=e.table_12_hsn_summary.rows.map(e=>`
    <tr>
      <td style="font-family: monospace; font-weight: 700;">${e.hsn}</td>
      <td class="text-center">${e.uqc||`—`}</td>
      <td class="text-right">${e.total_qty}</td>
      <td class="text-right">${P(e.taxable_value)}</td>
      <td class="text-right">${P(e.gst_amount)}</td>
      <td class="text-right font-bold">${P(e.total_value)}</td>
    </tr>
  `).join(``),_=`
    <div class="section-title">12. HSN Summary</div>
    <div style="font-size: 10px; color: #6b7280; margin-bottom: 8px;">${e.table_12_hsn_summary.description}</div>
    <table>
      <thead>
        <tr>
          <th>HSN</th>
          <th class="text-center">UQC</th>
          <th class="text-right">Total Quantity</th>
          <th class="text-right">Taxable Value</th>
          <th class="text-right">GST Amount</th>
          <th class="text-right">Total Value</th>
        </tr>
      </thead>
      <tbody>
        ${e.table_12_hsn_summary.rows.length===0?`
          <tr>
            <td colspan="6" class="text-center" style="padding: 16px; color: #9ca3af;">No HSN summaries recorded.</td>
          </tr>
        `:g}
      </tbody>
    </table>
  `;return I(`GSTR-1 Report Statement`,t,n,r+i+s+u+p+h+_)}var ce=(0,A.lazy)(()=>a(()=>import(`./PLReport-BlBVu_Jd.js`),__vite__mapDeps([0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,22,23,24,25,26]),import.meta.url)),le=(0,A.lazy)(()=>a(()=>import(`./MonthlyReport-APDXWADT.js`),__vite__mapDeps([27,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,28,23,29,24,25,26]),import.meta.url)),ue=(0,A.lazy)(()=>a(()=>import(`./ReceivablesReport-D7nebSbI.js`),__vite__mapDeps([30,1,2,9,4,10,3,5,6,7,8,11,12,13,14,15,16,17,18,19,31,32,20,21,22,23,24,25,26]),import.meta.url)),de=(0,A.lazy)(()=>a(()=>import(`./PayablesReport-J9xbgmh3.js`),__vite__mapDeps([33,1,2,9,4,10,3,5,6,7,8,11,12,13,14,15,16,17,18,19,20,21,22,23,34,35,36,24,25,26]),import.meta.url)),fe=(0,A.lazy)(()=>a(()=>import(`./StockValuationReport-BmOWAtan.js`),__vite__mapDeps([37,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,22,23,24,25,26]),import.meta.url)),pe=(0,A.lazy)(()=>a(()=>import(`./ITCReport-CKzXTLIy.js`),__vite__mapDeps([38,1,2,3,4,5,39,6,7,11,24,25,26]),import.meta.url)),me=(0,A.lazy)(()=>a(()=>import(`./GSTR1Report-CKmCzqjj.js`),__vite__mapDeps([40,1,2,3,4,5,24,6,7,11]),import.meta.url)),he=(0,A.lazy)(()=>a(()=>import(`./GSTR3BReport-A_ep9krc.js`),__vite__mapDeps([41,1,2,3,4,24,6,7,11,25,26]),import.meta.url)),L=(0,A.lazy)(()=>a(()=>import(`./RawMaterialStockValuationReport-DCY6qbcs.js`),__vite__mapDeps([42,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,22,23,24,25,26]),import.meta.url)),R=(0,A.lazy)(()=>a(()=>import(`./RawMaterialConsumptionReport-CSjIQ3C4.js`),__vite__mapDeps([43,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,24,25,26]),import.meta.url));function z(){let t=o(),[r,l]=i(),{data:d}=x(),f=_(e=>e.storeName)||_(e=>e.user?.store_name)||`PrintAway Partner Store`,{data:m}=s({queryKey:[`rawMaterialSettings`],queryFn:async()=>{try{return await C.getRawMaterialSettings()}catch(e){let t=await b.rawMaterialSettings.get(1);if(t)return t;throw e}}}),h=!!m?.enabled,[g,v]=(0,A.useState)(!1),[y,w]=(0,A.useState)(()=>new Date().getMonth()+1),[T,E]=(0,A.useState)(()=>new Date().getFullYear()),[P,F]=(0,A.useState)(!1),[I,z]=(0,A.useState)(0),[ge,_e]=(0,A.useState)(``),[ve,B]=(0,A.useState)([]),ye=async()=>{F(!0),z(0),B([]);let e=y,t=T,r=`${t}-${String(e).padStart(2,`0`)}-01`,i=new Date(t,e,0).getDate(),a=`${t}-${String(e).padStart(2,`0`)}-${String(i).padStart(2,`0`)}`,o=e=>{B(t=>[...t,e]),_e(e)};try{let i=new ee.default,s=[];z(1),o(`[01/10] Compiling Profit & Loss...`);let c=await k.getPL(r,a),l=await D.exportPL(c,!0);i.file(`01_Profit_Loss.xlsx`,l),s.push(`- 01_Profit_Loss.xlsx : Profit & Loss statement for the period.`),z(2),o(`[02/10] Compiling Monthly Summary...`);let u=await k.getMonthly(t),p=await D.exportMonthly(u,!0);i.file(`02_Monthly_Summary.xlsx`,p),s.push(`- 02_Monthly_Summary.xlsx : Monthly summary of Sales, Purchases, and margins for the year.`),z(3),o(`[03/10] Compiling Receivables...`);let m=await k.getReceivables({search:``,overdue_only:!1}),g=await D.exportReceivables(m,!0);i.file(`03_Receivables.xlsx`,g),s.push(`- 03_Receivables.xlsx : Current customer outstanding balances statement.`),z(4),o(`[04/10] Compiling Payables...`);let _=await k.getPayables({search:``,overdue_only:!1}),y=await D.exportPayables(_,!0);i.file(`04_Payables.xlsx`,y),s.push(`- 04_Payables.xlsx : Current supplier outstanding balances statement.`),z(5),o(`[05/10] Compiling Product Stock Valuation...`);let b=await k.getStockValuation({search:``,low_stock_only:!1}),x=await D.exportStockValuation(b,!0);i.file(`05_Stock_Valuation.xlsx`,x),s.push(`- 05_Stock_Valuation.xlsx : Current product inventory stock valuation statement.`),z(6),o(`[06/10] Compiling ITC Summary...`);let S=await k.getITC({from:r,to:a}),C=await D.exportITC(S,!0);i.file(`06_ITC_Summary.xlsx`,C),s.push(`- 06_ITC_Summary.xlsx : Input Tax Credit vs Output Tax summary report.`),z(7),o(`[07/10] Compiling GSTR-1...`);let w=await k.getGSTR1({from:r,to:a}),T=await D.exportGSTR1(w,!0);i.file(`07_GSTR1.xlsx`,T),s.push(`- 07_GSTR1.xlsx : Outward supplies GSTR-1 tables.`),z(8),o(`[08/10] Compiling GSTR-3B...`);try{let e=await k.getGSTR3B({from:r,to:a}),t=await D.exportGSTR3B(e,!0);i.file(`08_GSTR3B.xlsx`,t),s.push(`- 08_GSTR3B.xlsx : Consolidated outward and inward supplies tax offset liability report.`)}catch(e){if(e.message&&e.message.toLowerCase().includes(`composite`))o(`[08/10] GSTR-3B (Skipped: composite scheme taxpayer)`),s.push(`- 08_GSTR3B.xlsx : NOT INCLUDED (Filing entity is under GST Composite Scheme. Composite taxpayers file Form GST CMP-08 instead of GSTR-3B).`);else throw e}if(z(9),h){o(`[09/10] Compiling Raw Material Stock Valuation...`);let e=await k.getRawMaterialStockValuation({search:``,low_stock_only:!1}),t=await D.exportRawMaterialStockValuation(e,!0);i.file(`09_Raw_Material_Stock.xlsx`,t),s.push(`- 09_Raw_Material_Stock.xlsx : Current raw material inventory stock valuation statement.`)}else o(`[09/10] Raw Material Stock (Skipped: raw material tracking disabled)`),s.push(`- 09_Raw_Material_Stock.xlsx : NOT INCLUDED (Raw material tracking features are not enabled in settings).`);if(z(10),h){o(`[10/10] Compiling Raw Material Consumption...`);let e=await k.getRawMaterialConsumption({from:r,to:a}),t=await D.exportRawMaterialConsumption(e,!0);i.file(`10_Raw_Material_Consumption.xlsx`,t),s.push(`- 10_Raw_Material_Consumption.xlsx : Raw material consumption & wastage period rollup report.`)}else o(`[10/10] Raw Material Consumption (Skipped: raw material tracking disabled)`),s.push(`- 10_Raw_Material_Consumption.xlsx : NOT INCLUDED (Raw material tracking features are not enabled in settings).`);o(`Writing compliance README.txt summary...`);let E=d?.company_name||d?.name||f||`PrintAway Partner Store`,O=d?.gstin||`N/A`,A=[`January`,`February`,`March`,`April`,`May`,`June`,`July`,`August`,`September`,`October`,`November`,`December`],j=`PRINTAWAY BUSINESS — CA FILING PACK EXPORT SUMMARY
==============================================
Filing Period : ${A[e-1]} ${t} (${r} to ${a})
Generated At  : ${new Date().toString()}
Store Name    : ${E}
GSTIN         : ${O}

Report Files Status:
--------------------
${s.join(`
`)}

Notes:
- The above files are numbered sequentially to match standard CA audits workflows.
- All numbers are structured with raw excel float cell formatting for direct calculations support.
`;i.file(`README.txt`,j),o(`Zipping compilation archive...`);let M=await i.generateAsync({type:`blob`}),N=URL.createObjectURL(M),P=document.createElement(`a`);P.setAttribute(`href`,N),P.setAttribute(`download`,`svindo_ca_filing_pack_${A[e-1].toLowerCase()}_${t}.zip`),document.body.appendChild(P),P.click(),document.body.removeChild(P),URL.revokeObjectURL(N),n.success(`Filing Pack downloaded successfully!`),v(!1)}catch(e){console.error(e),o(`Error compiling filing pack: ${e.message||`Unknown error`}`),n.error(e.message||`Failed to download Filing Pack.`)}finally{F(!1)}},V=r.get(`tab`)||`pl`,[H,be]=(0,A.useState)(()=>{let e=new Date;return new Date(e.getFullYear(),e.getMonth(),1).toISOString().split(`T`)[0]}),[U,xe]=(0,A.useState)(()=>new Date().toISOString().split(`T`)[0]),[W,Se]=(0,A.useState)(()=>new Date().getFullYear()),[G,Ce]=(0,A.useState)(``),[K,we]=(0,A.useState)(!1),[q,Te]=(0,A.useState)(``),[J,Ee]=(0,A.useState)(!1),[De,Y]=(0,A.useState)(`b2b`),[Oe,X]=(0,A.useState)(!1),[Z,Q]=(0,A.useState)(null),[ke,Ae]=(0,A.useState)(``),[je,$]=(0,A.useState)(!1),Me=()=>{X(!1),Z&&(window.URL.revokeObjectURL(Z),Q(null))},Ne=e=>{l({tab:e})},Pe=async()=>{let i=[];if(V===`pl`)i=[`report`,`pl`,H,U];else if(V===`monthly`)i=[`report`,`monthly`,W];else if(V===`receivables`)i=[`report`,`receivables`,{search:G,overdue_only:K}];else if(V===`payables`)i=[`report`,`payables`,{search:G,overdue_only:K}];else if(V===`stock`)i=[`report`,`stock`,{search:G,category_id:q||void 0,low_stock_only:J}];else if(V===`itc`)i=[`report`,`itc`,H,U];else if(V===`gstr1`)i=[`report`,`gstr1`,H,U];else if(V===`gstr3b`||V===`raw_material_stock`||V===`raw_material_consumption`){n.info(`Print/PDF is not available for this report type. Please use Export CSV or Export Excel.`);return}let o=t.getQueryData(i);if(!o){n.warning(`Please wait for the report data to load before printing.`);return}$(!0);try{let t=``;V===`pl`?t=te(o,d):V===`monthly`?t=ne(o,d):V===`receivables`?t=re(o,d,r.get(`customerId`)?Number(r.get(`customerId`)):null):V===`payables`?t=ie(o,d,r.get(`vendorId`)?Number(r.get(`vendorId`)):null):V===`stock`?t=ae(o,d):V===`itc`?t=oe(o,d):V===`gstr1`&&(t=se(o,d));let n=(await a(async()=>{let{default:t}=await import(`./html2pdf-SyVOIZ-J.js`).then(t=>e(t.default,1));return{default:t}},__vite__mapDeps([44,1,45]),import.meta.url)).default,i=document.createElement(`div`);i.innerHTML=t,document.body.appendChild(i);let s=`${V}_report_${Date.now()}.pdf`,c={margin:10,filename:s,image:{type:`jpeg`,quality:.98},html2canvas:{scale:2,useCORS:!0,logging:!1},jsPDF:{unit:`mm`,format:`a4`,orientation:`portrait`},pagebreak:{mode:[`avoid-all`,`css`,`legacy`]}},l=await n().set(c).from(i).outputPdf(`blob`);document.body.removeChild(i),Q(window.URL.createObjectURL(l)),Ae(s),X(!0)}catch(e){console.error(`Failed to generate PDF:`,e),n.error(`Failed to generate report PDF`)}finally{$(!1)}},Fe=()=>{let e=[];V===`pl`?e=[`report`,`pl`,H,U]:V===`monthly`?e=[`report`,`monthly`,W]:V===`receivables`?e=[`report`,`receivables`,{search:G,overdue_only:K}]:V===`payables`?e=[`report`,`payables`,{search:G,overdue_only:K}]:V===`stock`?e=[`report`,`stock`,{search:G,category_id:q||void 0,low_stock_only:J}]:V===`itc`?e=[`report`,`itc`,H,U]:V===`gstr1`?e=[`report`,`gstr1`,H,U]:V===`gstr3b`?e=[`report`,`gstr3b`,H,U]:V===`raw_material_stock`?e=[`report`,`raw_material_stock`,{search:G,category_id:q,low_stock_only:J}]:V===`raw_material_consumption`&&(e=[`report`,`raw_material_consumption`,H,U]);let r=t.getQueryData(e);if(!r){n.warning(`Please wait for the report data to load before exporting.`);return}try{V===`pl`?N.exportPL(r):V===`monthly`?N.exportMonthly(r):V===`receivables`?N.exportReceivables(r):V===`payables`?N.exportPayables(r):V===`stock`?N.exportStockValuation(r):V===`itc`?N.exportITC(r):V===`gstr1`?N.exportGSTR1(r,De):V===`gstr3b`?N.exportGSTR3B(r):V===`raw_material_stock`?N.exportRawMaterialStockValuation(r):V===`raw_material_consumption`&&N.exportRawMaterialConsumption(r),n.success(`Report exported successfully!`)}catch(e){n.error(e?.message||`Failed to export CSV.`)}},Ie=()=>{let e=[];V===`pl`?e=[`report`,`pl`,H,U]:V===`monthly`?e=[`report`,`monthly`,W]:V===`receivables`?e=[`report`,`receivables`,{search:G,overdue_only:K}]:V===`payables`?e=[`report`,`payables`,{search:G,overdue_only:K}]:V===`stock`?e=[`report`,`stock`,{search:G,category_id:q||void 0,low_stock_only:J}]:V===`itc`?e=[`report`,`itc`,H,U]:V===`gstr1`?e=[`report`,`gstr1`,H,U]:V===`gstr3b`?e=[`report`,`gstr3b`,H,U]:V===`raw_material_stock`?e=[`report`,`raw_material_stock`,{search:G,category_id:q,low_stock_only:J}]:V===`raw_material_consumption`&&(e=[`report`,`raw_material_consumption`,H,U]);let r=t.getQueryData(e);if(!r){n.warning(`Please wait for the report data to load before exporting.`);return}try{V===`pl`?D.exportPL(r):V===`monthly`?D.exportMonthly(r):V===`receivables`?D.exportReceivables(r):V===`payables`?D.exportPayables(r):V===`stock`?D.exportStockValuation(r):V===`itc`?D.exportITC(r):V===`gstr1`?D.exportGSTR1(r):V===`gstr3b`?D.exportGSTR3B(r):V===`raw_material_stock`?D.exportRawMaterialStockValuation(r):V===`raw_material_consumption`&&D.exportRawMaterialConsumption(r),n.success(`Report exported to Excel successfully!`)}catch(e){n.error(e?.message||`Failed to export Excel.`)}},Le=[{key:`pl`,label:`P&L`},{key:`monthly`,label:`Monthly`},{key:`receivables`,label:`Receivables`},{key:`payables`,label:`Payables`},{key:`stock`,label:`Stock Valuation`},{key:`itc`,label:`ITC Summary`},{key:`gstr1`,label:`GSTR-1`},{key:`gstr3b`,label:`GSTR-3B`},...h?[{key:`raw_material_stock`,label:`Raw Material Stock`},{key:`raw_material_consumption`,label:`Raw Material Consumption`}]:[]];return(0,j.jsxs)(`div`,{className:O.pageContainer,style:{paddingTop:`16px`},children:[(0,j.jsxs)(`div`,{style:{padding:`0 8px`},children:[(0,j.jsxs)(`div`,{style:{display:`flex`,alignItems:`center`,justifyContent:`space-between`,marginBottom:`24px`,flexWrap:`wrap`,gap:`16px`},children:[(0,j.jsxs)(`div`,{style:{display:`flex`,alignItems:`center`,gap:`16px`,flexWrap:`wrap`},children:[(0,j.jsx)(`h1`,{style:{fontSize:`24px`,fontWeight:700,margin:0,color:`var(--text-primary)`},children:`Reports`}),(0,j.jsxs)(`button`,{onClick:()=>v(!0),style:{background:`linear-gradient(135deg, var(--gold, #FCA511) 0%, #d4af37 100%)`,color:`#111827`,border:`none`,padding:`6px 14px`,borderRadius:`20px`,fontSize:`12px`,fontWeight:700,cursor:`pointer`,display:`flex`,alignItems:`center`,gap:`6px`,boxShadow:`0 2px 4px rgba(0,0,0,0.1)`,transition:`transform 0.15s ease`},children:[(0,j.jsx)(p,{size:14}),`Download Filing Pack`]})]}),(0,j.jsx)(`div`,{style:{display:`flex`,gap:`4px`,background:`var(--surface)`,padding:`4px`,borderRadius:`8px`,border:`1px solid var(--border)`,overflowX:`auto`,maxWidth:`100%`},children:Le.map(e=>{let t=V===e.key;return(0,j.jsx)(`button`,{onClick:()=>Ne(e.key),style:{background:t?`rgba(234, 179, 8, 0.1)`:`transparent`,border:`none`,padding:`8px 16px`,borderRadius:`6px`,fontSize:`13px`,fontWeight:t?600:500,color:t?`var(--gold-dark)`:`var(--text-secondary)`,cursor:`pointer`,whiteSpace:`nowrap`,transition:`all 0.2s ease`},children:e.label},e.key)})})]}),(0,j.jsx)(M,{activeTab:V,fromDate:H,toDate:U,setFromDate:be,setToDate:xe,year:W,setYear:Se,search:G,setSearch:Ce,overdueOnly:K,setOverdueOnly:we,categoryId:q,setCategoryId:Te,lowStockOnly:J,setLowStockOnly:Ee,onPrint:Pe,onExportCSV:Fe,onExportExcel:Ie}),(0,j.jsx)(`div`,{style:{maxWidth:`1200px`,margin:`0 auto`},children:(0,j.jsx)(A.Suspense,{fallback:(0,j.jsx)(`div`,{style:{textAlign:`center`,padding:`40px`,color:`var(--text-secondary)`},children:`Loading component…`}),children:(0,j.jsx)(c,{mode:`wait`,children:(0,j.jsxs)(u.div,{initial:{opacity:0,y:10},animate:{opacity:1,y:0},exit:{opacity:0,y:-10},transition:{duration:.15},children:[V===`pl`&&(0,j.jsx)(ce,{fromDate:H,toDate:U}),V===`monthly`&&(0,j.jsx)(le,{year:W}),V===`receivables`&&(0,j.jsx)(ue,{search:G,overdueOnly:K}),V===`payables`&&(0,j.jsx)(de,{search:G,overdueOnly:K}),V===`stock`&&(0,j.jsx)(fe,{search:G,categoryId:q,lowStockOnly:J}),V===`itc`&&(0,j.jsx)(pe,{fromDate:H,toDate:U}),V===`gstr1`&&(0,j.jsx)(me,{fromDate:H,toDate:U,onActiveSubtableChange:Y}),V===`gstr3b`&&(0,j.jsx)(he,{fromDate:H,toDate:U}),V===`raw_material_stock`&&(0,j.jsx)(L,{search:G,categoryId:q,lowStockOnly:J}),V===`raw_material_consumption`&&(0,j.jsx)(R,{fromDate:H,toDate:U})]},V)})})})]}),(0,j.jsx)(`style`,{children:`
        @media screen {
          .print-only {
            display: none !important;
          }
        }
        @media print {
          .print-only {
            display: flex !important;
          }
          /* Hide everything except the print container area */
          body * {
            visibility: hidden;
            background: none !important;
            box-shadow: none !important;
          }
          #report-print-area, #report-print-area * {
            visibility: visible;
          }
          #report-print-area {
            position: absolute;
            left: 0;
            top: 0;
            width: 100vw;
            background: white !important;
            padding: 20px;
          }
          tr {
            break-inside: avoid;
          }
        }
      `}),g&&(0,j.jsx)(`div`,{style:{position:`fixed`,top:0,left:0,right:0,bottom:0,background:`rgba(0, 0, 0, 0.6)`,backdropFilter:`blur(4px)`,display:`flex`,alignItems:`center`,justifyContent:`center`,zIndex:1e3,padding:`16px`},children:(0,j.jsxs)(`div`,{style:{background:`var(--surface)`,border:`1px solid var(--border)`,borderRadius:`12px`,width:`100%`,maxWidth:`480px`,boxShadow:`0 8px 32px rgba(0,0,0,0.15)`,padding:`24px`,display:`flex`,flexDirection:`column`,gap:`20px`,position:`relative`},children:[(0,j.jsx)(`h3`,{style:{fontSize:`18px`,fontWeight:700,margin:0,color:`var(--text-primary)`,borderBottom:`1px solid var(--border)`,paddingBottom:`12px`},children:`Download CA Filing Pack`}),P?(0,j.jsxs)(`div`,{style:{display:`flex`,flexDirection:`column`,gap:`16px`},children:[(0,j.jsxs)(`div`,{style:{display:`flex`,alignItems:`center`,justifyContent:`space-between`},children:[(0,j.jsx)(`span`,{style:{fontSize:`13px`,fontWeight:600,color:`var(--gold, #FCA511)`},children:ge||`Initializing...`}),(0,j.jsxs)(`span`,{style:{fontSize:`13px`,color:`var(--text-secondary)`},children:[Math.round(I/10*100),`%`]})]}),(0,j.jsx)(`div`,{style:{height:`6px`,background:`var(--border)`,borderRadius:`3px`,width:`100%`,overflow:`hidden`},children:(0,j.jsx)(`div`,{style:{height:`100%`,background:`var(--gold, #FCA511)`,width:`${I/10*100}%`,transition:`width 0.3s ease`}})}),(0,j.jsx)(`div`,{style:{background:`var(--bg-secondary)`,borderRadius:`6px`,padding:`12px`,fontSize:`11.5px`,fontFamily:`monospace`,maxHeight:`140px`,overflowY:`auto`,display:`flex`,flexDirection:`column`,gap:`4px`,color:`var(--text-secondary)`,border:`1px solid var(--border)`},children:ve.map((e,t)=>(0,j.jsx)(`div`,{children:e},t))})]}):(0,j.jsxs)(j.Fragment,{children:[(0,j.jsx)(`p`,{style:{fontSize:`13px`,color:`var(--text-secondary)`,margin:0,lineHeight:1.5},children:`Generate a consolidated ZIP archive containing all 10 standard tax compliance reports in styled Excel worksheets for CA audit reviews.`}),(0,j.jsxs)(`div`,{style:{display:`flex`,gap:`16px`},children:[(0,j.jsxs)(`div`,{style:{flex:1,display:`flex`,flexDirection:`column`,gap:`6px`},children:[(0,j.jsx)(`span`,{style:{fontSize:`11px`,fontWeight:600,color:`var(--text-secondary)`},children:`Select Month`}),(0,j.jsx)(`select`,{value:y,onChange:e=>w(Number(e.target.value)),style:{padding:`8px 12px`,borderRadius:`6px`,border:`1px solid var(--border)`,background:`transparent`,color:`var(--text-primary)`,outline:`none`,fontSize:`13.5px`},children:Array.from({length:12},(e,t)=>{let n=new Date(2026,t,1).toLocaleString(`en-US`,{month:`long`});return(0,j.jsx)(`option`,{value:t+1,children:n},t+1)})})]}),(0,j.jsxs)(`div`,{style:{flex:1,display:`flex`,flexDirection:`column`,gap:`6px`},children:[(0,j.jsx)(`span`,{style:{fontSize:`11px`,fontWeight:600,color:`var(--text-secondary)`},children:`Select Year`}),(0,j.jsx)(`select`,{value:T,onChange:e=>E(Number(e.target.value)),style:{padding:`8px 12px`,borderRadius:`6px`,border:`1px solid var(--border)`,background:`transparent`,color:`var(--text-primary)`,outline:`none`,fontSize:`13.5px`},children:Array.from({length:5},(e,t)=>{let n=new Date().getFullYear()-2+t;return(0,j.jsx)(`option`,{value:n,children:n},n)})})]})]}),(0,j.jsxs)(`div`,{style:{display:`flex`,justifyContent:`flex-end`,gap:`12px`,borderTop:`1px solid var(--border)`,paddingTop:`16px`,marginTop:`8px`},children:[(0,j.jsx)(`button`,{onClick:()=>v(!1),style:{background:`none`,border:`1px solid var(--border)`,padding:`8px 16px`,borderRadius:`6px`,fontSize:`13px`,fontWeight:500,color:`var(--text-secondary)`,cursor:`pointer`},children:`Cancel`}),(0,j.jsx)(`button`,{onClick:ye,style:{background:`var(--gold, #FCA511)`,border:`none`,padding:`8px 20px`,borderRadius:`6px`,fontSize:`13px`,fontWeight:600,color:`#111827`,cursor:`pointer`},children:`Generate Pack`})]})]})]})}),(0,j.jsx)(S,{open:Oe,url:Z,fileName:ke,onClose:Me})]})}export{z as default};