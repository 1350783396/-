<template>
  <div v-if="visible" class="modal-backdrop" @click.self="$emit('close')">
    <div class="modal">
      <div class="modal-header">
        <span>表头字段自定义映射 — {{ datasetLabel }}</span>
        <button class="btn btn-sm" @click="$emit('close')">关闭</button>
      </div>
      <div class="modal-body">
        <p style="margin-top:0;color:#6b7280;font-size:12px;">
          已自动读取文件首行表头（{{ headers.length }} 列）并智能匹配。调整后点击“保存并持久化”，下次导入同类账单将自动沿用。
        </p>
        <div v-for="rule in targetFields" :key="rule.targetField" style="display:grid;grid-template-columns:180px 1fr;gap:10px;align-items:center;margin-bottom:10px;">
          <div>
            <span style="font-weight:600;">{{ rule.displayName }}</span>
            <span v-if="rule.required" style="color:#dc2626;margin-left:4px;">*</span>
            <div style="font-size:11px;color:#9ca3af;">{{ rule.targetField }}</div>
          </div>
          <select v-model="localMap[rule.targetField]">
            <option value="">-- 未映射 / 跳过 --</option>
            <option v-for="h in headers" :key="h" :value="h">{{ h }}</option>
          </select>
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
import { ref, watch } from 'vue'

const props = defineProps({
  visible: Boolean,
  datasetType: String,
  datasetLabel: String,
  headers: { type: Array, default: () => [] },
  targetFields: { type: Array, default: () => [] },
  initialMapping: { type: Object, default: () => ({}) }
})

const emit = defineEmits(['close', 'saved'])
const localMap = ref({})
const saving = ref(false)

watch(() => props.visible, (val) => {
  if (val) {
    localMap.value = { ...props.initialMapping }
  }
}, { immediate: true })

async function save() {
  saving.value = true
  try {
    const cleaned = {}
    for (const [k, v] of Object.entries(localMap.value)) {
      if (v) cleaned[k] = v
    }
    await fetch(`/api/mappings/${props.datasetType}`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(cleaned)
    })
    emit('saved', { datasetType: props.datasetType, mapping: cleaned })
    emit('close')
  } finally {
    saving.value = false
  }
}
</script>
