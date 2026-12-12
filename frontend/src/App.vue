<template>
  <div class="container">
    <div class="header">
      <div>
        <h1>电商多平台智能对账 &amp; SKU 真实利润核算台</h1>
        <div class="subtitle">支持抖店 / 拼多多 CSV &amp; XLSX 流式解析 · 区分仅退款未发货 vs 退货退款照扣运费 · 4-Sheet 底稿导出</div>
      </div>
      <div style="display:flex;gap:10px;align-items:center;flex-wrap:wrap;">
        <span style="display:inline-flex;align-items:center;gap:6px;padding:6px 12px;border-radius:999px;background:#ecfdf5;color:#059669;border:1px solid #a7f3d0;font-size:12px;font-weight:700;">
          🔒 纯本地运行 · 数据零上云
        </span>
        <button class="btn" @click="licenseModalVisible = true">
          <span :class="license.isActivated ? 'badge badge-success' : 'badge badge-warning'">
            {{ license.isActivated ? '专业版已激活' : `免费试用 ${license.trialRemaining}/${license.trialLimit}` }}
          </span>
          <span>授权管理</span>
        </button>
        <button v-if="report" class="btn btn-success" @click="exportExcel">
          导出 4-Sheet Excel 底稿
        </button>
      </div>
    </div>

    <!-- 4 File Drag & Drop Zone -->
    <div class="card">
      <div class="drop-grid">
        <div
          v-for="slot in slots"
          :key="slot.key"
          class="drop-box"
          :class="{ loaded: !!files[slot.key], dragging: draggingKey === slot.key }"
          @dragover.prevent="draggingKey = slot.key"
          @dragleave.prevent="draggingKey = ''"
          @drop.prevent="onDrop(slot.key, $event)"
          @click="triggerFileInput(slot.key)"
        >
          <input
            :ref="el => fileInputs[slot.key] = el"
            type="file"
            accept=".csv,.xlsx"
            style="display:none"
            @change="onFileChange(slot.key, $event)"
          />
          <div style="font-weight:700;margin-bottom:4px;">
            {{ slot.label }}
            <span v-if="slot.required" style="color:#dc2626;">*</span>
          </div>
          <div v-if="!files[slot.key]" style="color:#6b7280;font-size:12px;">
            拖拽 CSV / XLSX 到此处，或点击选择
          </div>
          <div v-else style="font-size:12px;">
            <div style="color:#2563eb;font-weight:600;word-break:break-all;">{{ files[slot.key].name }}</div>
            <div style="color:#6b7280;margin-top:4px;">{{ formatSize(files[slot.key].size) }} · 已读取 {{ (inspectCache[slot.key]?.headers || []).length }} 列</div>
            <button class="btn btn-sm" style="margin-top:8px;" @click.stop="openMapping(slot.key)">
              字段映射配置
            </button>
          </div>
        </div>
      </div>

      <div style="display:flex;justify-content:space-between;align-items:center;flex-wrap:wrap;gap:10px;">
        <div style="display:flex;gap:8px;flex-wrap:wrap;align-items:center;">
          <button class="btn" :disabled="running" @click="runDemo">
            {{ running ? '演示核算中...' : '🧪 一键跑 2 万行仿真账单演示' }}
          </button>
          <button class="btn" @click="openMappingToolbar">
            ⚙️ 自定义表头映射
          </button>
        </div>
        <button class="btn btn-primary" :disabled="!files.Orders || running" @click="runReconcile">
          {{ running ? '正在流式解析与对账核算...' : '开始智能对账与利润核算' }}
        </button>
      </div>
      <div v-if="errorBanner" style="margin-top:12px;padding:10px 12px;border-radius:8px;background:#fef2f2;color:#dc2626;font-size:13px;">
        {{ errorBanner }}
      </div>
    </div>

    <!-- Results Dashboard -->
    <template v-if="report">
      <div class="kpi-grid">
        <div class="kpi-card">
          <div class="kpi-label">真实净利润 ({{ report.overview.periodLabel }})</div>
          <div class="kpi-value" :class="report.overview.totalNetProfit >= 0 ? 'pos' : 'neg'">
            ¥{{ fmt(report.overview.totalNetProfit) }}
          </div>
          <div class="kpi-sub">整体净利率 {{ report.overview.overallMarginPct }}%</div>
        </div>
        <div class="kpi-card">
          <div class="kpi-label">资金账单净回款</div>
          <div class="kpi-value">¥{{ fmt(report.overview.totalFundNetSettled) }}</div>
          <div class="kpi-sub">买家实付 ¥{{ fmt(report.overview.totalGrossSales) }} / 退款 ¥{{ fmt(report.overview.totalRefundAmount) }}</div>
        </div>
        <div class="kpi-card">
          <div class="kpi-label">发出运费 &amp; 推广费</div>
          <div class="kpi-value">¥{{ fmt(report.overview.totalShippingCost + report.overview.totalAdSpend) }}</div>
          <div class="kpi-sub">运费 ¥{{ fmt(report.overview.totalShippingCost) }} · 推广 ¥{{ fmt(report.overview.totalAdSpend) }}</div>
        </div>
        <div class="kpi-card">
          <div class="kpi-label">订单结构 (共 {{ report.overview.totalOrderRows }} 单)</div>
          <div class="kpi-value" style="font-size:15px;line-height:1.5;">
            成交 {{ report.overview.completedOrderCount }} · 仅退款 {{ report.overview.refundOnlyUnshippedCount }} · 退货 {{ report.overview.returnRefundShippedCount }}
          </div>
          <div class="kpi-sub">退货退款已按规则照扣发出运费</div>
        </div>
        <div class="kpi-card">
          <div class="kpi-label">异常红警扫描</div>
          <div class="kpi-value" style="font-size:15px;line-height:1.5;">
            <span class="neg">亏损爆款 {{ report.overview.lossMakingBestsellerCount }}</span> ·
            <span style="color:#d97706;">跨期 {{ report.overview.crossPeriodRefundCount }}</span> ·
            <span style="color:#d97706;">缺成本 {{ report.overview.missingCostSkuCount }}</span>
          </div>
          <div class="kpi-sub">详见下方“异常预警清单”</div>
        </div>
      </div>

      <div class="card">
        <div class="tabs">
          <div class="tab" :class="{ active: activeTab === 'sku' }" @click="activeTab = 'sku'">
            SKU 真实利润榜 ({{ report.skuSummaries.length }})
          </div>
          <div class="tab" :class="{ active: activeTab === 'alerts' }" @click="activeTab = 'alerts'">
            异常预警清单 ({{ report.alerts.length }})
          </div>
          <div class="tab" :class="{ active: activeTab === 'orders' }" @click="switchOrdersTab">
            订单对账明细 ({{ report.totalOrderDetails }})
          </div>
        </div>

        <!-- Tab 1: SKU Profit -->
        <div v-if="activeTab === 'sku'" class="table-wrap">
          <table>
            <thead>
              <tr>
                <th>SKU编码</th>
                <th>商品名称</th>
                <th class="num">总单数</th>
                <th class="num">仅退款(免运费)</th>
                <th class="num">退货(扣运费)</th>
                <th class="num">净回款</th>
                <th class="num">佣金</th>
                <th class="num">发出运费</th>
                <th class="num">推广费</th>
                <th class="num">拿货成本</th>
                <th class="num">真实净利润</th>
                <th class="num">净利率</th>
                <th>状态标记</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="s in report.skuSummaries" :key="s.skuId" :style="s.netProfit < 0 ? { backgroundColor: '#fef2f2' } : {}">
                <td style="font-family:monospace;">{{ s.skuId }}</td>
                <td>{{ s.skuName }}</td>
                <td class="num">{{ s.totalOrders }}</td>
                <td class="num">{{ s.refundOnlyUnshippedCount }}</td>
                <td class="num">{{ s.returnRefundShippedCount }}</td>
                <td class="num">¥{{ fmt(s.netSettledRevenue) }}</td>
                <td class="num">¥{{ fmt(s.platformCommission) }}</td>
                <td class="num">¥{{ fmt(s.shippingCost) }}</td>
                <td class="num">¥{{ fmt(s.adSpend) }}</td>
                <td class="num">¥{{ fmt(s.productCost) }}</td>
                <td class="num" :class="s.netProfit >= 0 ? 'pos' : 'neg'">¥{{ fmt(s.netProfit) }}</td>
                <td class="num" :class="s.profitMarginPct >= 0 ? 'pos' : 'neg'">{{ s.profitMarginPct }}%</td>
                <td>
                  <span v-if="s.netProfit < 0" class="badge badge-critical" style="margin-right:4px;">倒贴亏损</span>
                  <span v-if="s.isLossMakingBestseller" class="badge badge-critical" style="margin-right:4px;">亏损爆款红警</span>
                  <span v-if="s.isMissingCost" class="badge badge-warning">缺失成本</span>
                  <span v-if="s.netProfit >= 0 && !s.isLossMakingBestseller && !s.isMissingCost" class="badge badge-success">健康</span>
                </td>
              </tr>
            </tbody>
          </table>
        </div>

        <!-- Tab 2: Alerts -->
        <div v-if="activeTab === 'alerts'">
          <div v-if="report.alerts.length === 0" style="padding:24px;text-align:center;color:#6b7280;">
            未检测到亏损爆款、跨期退款或缺失成本异常。
          </div>
          <div v-for="(a, idx) in report.alerts" :key="idx" style="border:1px solid #e5e7eb;border-radius:8px;padding:12px;margin-bottom:10px;display:flex;justify-content:space-between;align-items:center;gap:12px;">
            <div>
              <div style="display:flex;align-items:center;gap:8px;margin-bottom:4px;">
                <span class="badge" :class="a.severity === 'CRITICAL' ? 'badge-critical' : 'badge-warning'">{{ a.category }}</span>
                <span style="font-weight:700;">{{ a.title }}</span>
              </div>
              <div style="font-size:12px;color:#6b7280;">{{ a.detail }}</div>
            </div>
            <div style="font-weight:700;white-space:nowrap;" :class="a.impactAmount >= 0 ? 'pos' : 'neg'">
              ¥{{ fmt(a.impactAmount) }}
            </div>
          </div>
        </div>

        <!-- Tab 3: Order Details -->
        <div v-if="activeTab === 'orders'">
          <div style="display:flex;gap:10px;margin-bottom:12px;flex-wrap:wrap;align-items:center;">
            <select v-model="orderFilter" style="width:180px;" @change="loadOrders(1)">
              <option value="all">全部订单</option>
              <option value="refundOnly">仅退款(未发货)</option>
              <option value="returnRefund">退货退款(照扣运费)</option>
              <option value="crossPeriod">跨期退款</option>
              <option value="missingCost">缺失SKU成本</option>
              <option value="loss">亏损订单</option>
            </select>
            <input type="text" v-model="orderSearch" placeholder="搜索订单号 / SKU编码 / 商品名..." style="width:260px;" @keyup.enter="loadOrders(1)" />
            <button class="btn btn-sm" @click="loadOrders(1)">筛选</button>
          </div>
          <div class="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>订单号</th>
                  <th>平台</th>
                  <th>SKU</th>
                  <th>对账分类</th>
                  <th class="num">资金净回款</th>
                  <th class="num">发出运费</th>
                  <th class="num">商品成本</th>
                  <th class="num">分摊推广</th>
                  <th class="num">单笔净利</th>
                  <th>备注</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="o in orderPage.items" :key="o.orderId + o.skuId + o.reconcileLabel">
                  <td style="font-family:monospace;">{{ o.orderId }}</td>
                  <td>{{ o.platform }}</td>
                  <td style="font-family:monospace;">{{ o.skuId }}</td>
                  <td>
                    <span class="badge" :class="o.isCrossPeriodRefund ? 'badge-warning' : 'badge-info'">{{ o.reconcileLabel }}</span>
                  </td>
                  <td class="num">¥{{ fmt(o.fundNetAmount) }}</td>
                  <td class="num">¥{{ fmt(o.shippingDeducted) }}</td>
                  <td class="num">¥{{ fmt(o.productCostDeducted) }}</td>
                  <td class="num">¥{{ fmt(o.allocatedAdSpend) }}</td>
                  <td class="num" :class="o.orderNetProfit >= 0 ? 'pos' : 'neg'">¥{{ fmt(o.orderNetProfit) }}</td>
                  <td style="color:#6b7280;font-size:12px;">{{ o.remarks }}</td>
                </tr>
              </tbody>
            </table>
          </div>
          <div style="display:flex;justify-content:space-between;align-items:center;margin-top:10px;font-size:12px;color:#6b7280;">
            <span>共 {{ orderPage.total }} 条记录，当前第 {{ orderPage.page }} 页</span>
            <div style="display:flex;gap:8px;">
              <button class="btn btn-sm" :disabled="orderPage.page <= 1" @click="loadOrders(orderPage.page - 1)">上一页</button>
              <button class="btn btn-sm" :disabled="orderPage.page * orderPage.pageSize >= orderPage.total" @click="loadOrders(orderPage.page + 1)">下一页</button>
            </div>
          </div>
        </div>
      </div>
    </template>

    <MappingModal
      :visible="mappingModal.visible"
      :dataset-type="mappingModal.datasetType"
      :allow-switch-type="mappingModal.allowSwitchType"
      :inspect-cache="inspectCache"
      :custom-mappings="customMappings"
      @close="mappingModal.visible = false"
      @saved="onMappingSaved"
    />

    <LicenseModal
      :visible="licenseModalVisible"
      :status="license"
      @close="licenseModalVisible = false"
      @activated="license = $event"
    />
  </div>
</template>

<script setup>
import { ref, reactive, onMounted } from 'vue'
import MappingModal from './components/MappingModal.vue'
import LicenseModal from './components/LicenseModal.vue'

const slots = [
  { key: 'Orders', formField: 'ordersFile', label: '1. 订单明细表', required: true },
  { key: 'Funds', formField: 'fundsFile', label: '2. 资金/货款账单', required: false },
  { key: 'AdSpend', formField: 'adSpendFile', label: '3. 推广费明细表', required: false },
  { key: 'SkuCost', formField: 'skuCostFile', label: '4. SKU 成本表', required: false }
]

const files = reactive({ Orders: null, Funds: null, AdSpend: null, SkuCost: null })
const inspectCache = reactive({})
const customMappings = reactive({})
const fileInputs = reactive({})
const draggingKey = ref('')
const running = ref(false)
const errorBanner = ref('')
const report = ref(null)
const activeTab = ref('sku')

const orderFilter = ref('all')
const orderSearch = ref('')
const orderPage = reactive({ items: [], total: 0, page: 1, pageSize: 50 })

const license = ref({ machineCode: '', isActivated: false, trialRemaining: 3, trialLimit: 3, message: '' })
const licenseModalVisible = ref(false)

const mappingModal = reactive({
  visible: false,
  datasetType: 'Orders',
  allowSwitchType: false
})

onMounted(async () => {
  try {
    const res = await fetch('/api/license/status')
    if (res.ok) license.value = await res.json()
  } catch {}
})

function triggerFileInput(key) {
  fileInputs[key]?.click()
}

function onFileChange(key, evt) {
  const f = evt.target.files?.[0]
  if (f) handleFileSelected(key, f)
}

function onDrop(key, evt) {
  draggingKey.value = ''
  const f = evt.dataTransfer.files?.[0]
  if (f) handleFileSelected(key, f)
}

async function handleFileSelected(key, file) {
  files[key] = file
  errorBanner.value = ''
  const fd = new FormData()
  fd.append('file', file)
  fd.append('datasetType', key)
  try {
    const res = await fetch('/api/inspect-headers', { method: 'POST', body: fd })
    if (res.ok) {
      const data = await res.json()
      inspectCache[key] = data
      if (!customMappings[key]) {
        customMappings[key] = { ...data.suggestedMapping }
      }
    }
  } catch (err) {
    errorBanner.value = '读取文件表头失败：' + err.message
  }
}

function openMapping(key) {
  mappingModal.datasetType = key
  mappingModal.allowSwitchType = false
  mappingModal.visible = true
}

function openMappingToolbar() {
  mappingModal.datasetType = 'Orders'
  mappingModal.allowSwitchType = true
  mappingModal.visible = true
}

function onMappingSaved({ datasetType, mapping }) {
  customMappings[datasetType] = mapping
}

async function runDemo() {
  running.value = true
  errorBanner.value = ''
  try {
    const res = await fetch('/api/reconcile/demo', { method: 'POST' })
    const data = await res.json()
    if (!res.ok) {
      errorBanner.value = data.message || '演示核算失败'
      return
    }
    report.value = data
    activeTab.value = 'sku'
    orderPage.items = data.orderDetailsPreview || []
    orderPage.total = data.totalOrderDetails || 0
    orderPage.page = 1
  } catch (err) {
    errorBanner.value = '演示请求失败：' + err.message
  } finally {
    running.value = false
  }
}

async function runReconcile() {
  running.value = true
  errorBanner.value = ''
  try {
    const fd = new FormData()
    for (const s of slots) {
      if (files[s.key]) fd.append(s.formField, files[s.key])
    }
    fd.append('mappings', JSON.stringify(customMappings))

    const res = await fetch('/api/reconcile', { method: 'POST', body: fd })
    const data = await res.json()
    if (res.status === 402) {
      if (data.license) license.value = data.license
      licenseModalVisible.value = true
      errorBanner.value = data.message || '免费试算次数已用完，请激活后继续使用。'
      return
    }
    if (!res.ok) {
      errorBanner.value = data.message || '对账核算失败'
      return
    }
    report.value = data
    if (data.license) license.value = data.license
    activeTab.value = 'sku'
    orderPage.items = data.orderDetailsPreview || []
    orderPage.total = data.totalOrderDetails || 0
    orderPage.page = 1
  } catch (err) {
    errorBanner.value = '请求失败：' + err.message
  } finally {
    running.value = false
  }
}

function switchOrdersTab() {
  activeTab.value = 'orders'
  if (report.value) loadOrders(1)
}

async function loadOrders(page) {
  if (!report.value) return
  const params = new URLSearchParams({
    page: String(page),
    pageSize: String(orderPage.pageSize),
    filter: orderFilter.value,
    search: orderSearch.value
  })
  const res = await fetch(`/api/reports/${report.value.reportId}/orders?${params}`)
  if (res.ok) {
    const data = await res.json()
    orderPage.items = data.items
    orderPage.total = data.total
    orderPage.page = data.page
  }
}

function exportExcel() {
  if (!report.value) return
  window.location.href = `/api/reports/${report.value.reportId}/export`
}

function fmt(n) {
  return Number(n || 0).toLocaleString('zh-CN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
}

function formatSize(bytes) {
  if (bytes < 1024) return bytes + ' B'
  if (bytes < 1024 * 1024) return (bytes / 1024).toFixed(1) + ' KB'
  return (bytes / (1024 * 1024)).toFixed(2) + ' MB'
}
</script>
