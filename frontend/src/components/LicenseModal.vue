<template>
  <div v-if="visible" class="modal-backdrop" @click.self="$emit('close')">
    <div class="modal" style="max-width:520px;">
      <div class="modal-header">
        <span>离线授权激活 (HMAC-SHA256)</span>
        <button class="btn btn-sm" @click="$emit('close')">关闭</button>
      </div>
      <div class="modal-body">
        <div style="background:#f8fafc;border:1px solid #e5e7eb;border-radius:8px;padding:12px;margin-bottom:14px;">
          <div style="font-size:12px;color:#6b7280;">当前授权状态</div>
          <div style="margin-top:4px;font-weight:700;" :style="{ color: status.isActivated ? '#059669' : '#d97706' }">
            {{ status.isActivated ? '✅ 已激活专业版' : `⏳ 免费试用中（剩余 ${status.trialRemaining}/${status.trialLimit} 次）` }}
          </div>
          <div style="font-size:12px;color:#6b7280;margin-top:6px;">{{ status.message }}</div>
        </div>

        <div style="margin-bottom:14px;">
          <label style="display:block;font-weight:600;margin-bottom:6px;">本机机器码</label>
          <div style="display:flex;gap:8px;">
            <input type="text" :value="status.machineCode" readonly style="font-family:monospace;background:#f9fafb;" />
            <button class="btn" @click="copyCode">{{ copied ? '已复制' : '复制' }}</button>
          </div>
          <div style="font-size:11px;color:#9ca3af;margin-top:4px;">
            可使用附带算号脚本 <code>python scripts/keygen.py {{ status.machineCode }}</code> 生成离线卡密。
          </div>
        </div>

        <div v-if="!status.isActivated">
          <label style="display:block;font-weight:600;margin-bottom:6px;">输入离线激活卡密</label>
          <input type="text" v-model="licenseKey" placeholder="PRO-XXXXX-XXXXX-XXXXX-XXXXX" style="font-family:monospace;" />
          <div v-if="errorMsg" style="color:#dc2626;font-size:12px;margin-top:6px;">{{ errorMsg }}</div>
        </div>
      </div>
      <div class="modal-footer">
        <button class="btn" @click="$emit('close')">关闭</button>
        <button v-if="!status.isActivated" class="btn btn-primary" :disabled="loading || !licenseKey.trim()" @click="activate">
          {{ loading ? '校验中...' : '立即离线激活' }}
        </button>
      </div>
    </div>
  </div>
</template>

<script setup>
import { ref } from 'vue'

const props = defineProps({
  visible: Boolean,
  status: { type: Object, required: true }
})

const emit = defineEmits(['close', 'activated'])
const licenseKey = ref('')
const loading = ref(false)
const errorMsg = ref('')
const copied = ref(false)

async function copyCode() {
  try {
    await navigator.clipboard.writeText(props.status.machineCode || '')
    copied.value = true
    setTimeout(() => { copied.value = false }, 1500)
  } catch {}
}

async function activate() {
  loading.value = true
  errorMsg.value = ''
  try {
    const res = await fetch('/api/license/activate', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ licenseKey: licenseKey.value.trim() })
    })
    const data = await res.json()
    if (!res.ok) {
      errorMsg.value = data.message || '激活失败'
      return
    }
    emit('activated', data)
    emit('close')
  } catch (err) {
    errorMsg.value = err.message
  } finally {
    loading.value = false
  }
}
</script>
