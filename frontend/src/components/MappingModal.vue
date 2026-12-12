<template>
  <div v-if="visible" class="modal-backdrop" @click.self="$emit('close')">
    <div class="modal">
      <div class="modal-header">
        <span>表头字段自定义映射 — {{ currentLabel }}</span>
        <button class="btn btn-sm" @click="$emit('close')">关闭</button>
      </div>
      <div class="modal-body">
        <div v-if="allowSwitchType" style="display:flex;gap:8px;margin-bottom:12px;flex-wrap:wrap;">
          <button
            v-for="t in datasetOptions"
            :key="t.key"
            class="btn btn-sm"
            :class="{ 'btn-primary': activeType === t.key }"
            @click="switchDataset(t.key)"
          >
            {{ t.label }}
          </button>
        </div>
        <p style="margin-top:0;color:#6b7280;font-size:12px;">
          <template v-if="activeHeaders.length > 0">
            已自动读取文件首行表头（{{ activeHeaders.length }} 列）并智能匹配。调整后点击“保存并持久化”，下次导入同类账单将自动沿用。
          </template>
          <template v-else>
            当前尚未上传该表文件，可直接填写或修改各字段对应的 Excel/CSV 列名并持久化保存；上传文件后也可下拉选择首行表头。
          </template>
        </p>
        <div v-for="rule in activeRules" :key="rule.targetField" style="display:grid;grid-template-columns:180px 1fr;gap:10px;align-items:center;margin-bottom:10px;">
          <div>
            <span style="font-weight:600;">{{ rule.displayName }}</span>
            <span v-if="rule.required" style="color:#dc2626;margin-left:4px;">*</span>
            <div style="font-size:11px;color:#9ca3af;">{{ rule.targetField }}</div>
          </div>
          <select v-if="activeHeaders.length > 0" v-model="localMap[rule.targetField]">
            <option value="">-- 未映射 / 跳过 --</option>
            <option v-for="h in activeHeaders" :key="h" :value="h">{{ h }}</option>
          </select>
          <input
            v-else
            type="text"
            v-model="localMap[rule.targetField]"
            placeholder="输入账单中的表头列名（留空则按默认别名自动匹配）"
          />
        </div>
      </div>
      <div class="modal-footer">
        <button class="btn" @click="$emit('close')">取消</button>
        <button class="btn btn-primary" :disabled="saving" @click="save">
          {{ saving ? '保存中...' : '保存并持久化' }}
        </button>
      </div>
    </div>
  </div>
</template>

<script setup>
import { ref, computed, watch } from 'vue'

const datasetOptions = [
  { key: 'Orders', label: '订单明细表' },
  { key: 'Funds', label: '资金/货款账单' },
  { key: 'AdSpend', label: '推广费明细' },
  { key: 'SkuCost', label: 'SKU 成本表' }
]

const props = defineProps({
  visible: Boolean,
  datasetType: { type: String, default: 'Orders' },
  allowSwitchType: { type: Boolean, default: false },
  inspectCache: { type: Object, default: () => ({}) },
  customMappings: { type: Object, default: () => ({}) }
})

const emit = defineEmits(['close', 'saved'])
const activeType = ref('Orders')
const localMap = ref({})
const fetchedRules = ref([])
const saving = ref(false)

const currentLabel = computed(() => datasetOptions.find(d => d.key === activeType.value)?.label || activeType.value)
const activeHeaders = computed(() => props.inspectCache[activeType.value]?.headers || [])
const activeRules = computed(() => props.inspectCache[activeType.value]?.targetFields || fetchedRules.value)

watch(() => props.visible, async (val) => {
  if (val) {
    activeType.value = props.datasetType || 'Orders'
    await loadTypeData(activeType.value)
  }
}, { immediate: true })

async function switchDataset(key) {
  activeType.value = key
  await loadTypeData(key)
}

async function loadTypeData(key) {
  const cached = props.inspectCache[key]
  const existing = props.customMappings[key]
  if (cached) {
    fetchedRules.value = cached.targetFields || []
    localMap.value = { ...(existing || cached.suggestedMapping || {}) }
    return
  }

  try {
    const res = await fetch(`/api/mappings/${key}`)
    if (res.ok) {
      const data = await res.json()
      fetchedRules.value = data.rules || []
      localMap.value = { ...(existing || data.savedMapping || {}) }
    }
  } catch {}
}

async function save() {
  saving.value = true
  try {
    const cleaned = {}
    for (const [k, v] of Object.entries(localMap.value)) {
      if (v && String(v).trim()) cleaned[k] = String(v).trim()
    }
    await fetch(`/api/mappings/${activeType.value}`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(cleaned)
    })
    emit('saved', { datasetType: activeType.value, mapping: cleaned })
    emit('close')
  } finally {
    saving.value = false
  }
}
</script>
