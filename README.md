# 电商多平台（抖店/拼多多）智能对账 & SKU 真实利润核算台

## 技术栈
- **后端**：.NET 8 Web API + MiniExcel（流式读取 CSV/XLSX + 导出 4-Sheet Excel 底稿）
- **前端**：Vue 3 + Vite（静态资源统一托管在 `wwwroot`，Windows 双击 `EcommerceReconciliation.exe` 自动打开浏览器）
- **脚本工具**：
  - `scripts/keygen.py`：本地机器码 + HMAC-SHA256 离线激活卡密生成器
  - `scripts/generate_mock_data.py`：20,000 行仿真测试账单生成器

## 核心功能
1. **4 类账单直拖解析**：订单明细、资金/货款账单、推广费明细、SKU 成本表（支持 CSV UTF-8/GBK 与 XLSX）。
2. **精准利润核算规则**：
   - 区分 **仅退款（未发货·免运费）** 与 **退货退款（已发货·照扣发出运费）**。
   - 自动检测 **跨期退款**、**缺失成本 SKU**、**亏损爆款红警**。
3. **表头字段自定义映射弹窗**：自动读取首行表头下拉匹配，并持久化保存映射配置。
4. **离线授权与试算限制**：基于本机机器码 + HMAC-SHA256 校验，未激活限免费试算 3 次。
5. **4-Sheet Excel 底稿导出**：`总览看板`、`SKU真实利润明细`、`订单对账明细`、`异常预警清单`。

## 本地开发与构建
```bash
# 1. 构建前端到 src/Reconciliation.Api/wwwroot
cd frontend && npm install && npm run build

# 2. 运行单元测试
dotnet test src/Reconciliation.Tests/Reconciliation.Tests.csproj

# 3. 发布 Windows x64 单文件 exe
dotnet publish src/Reconciliation.Api/Reconciliation.Api.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish/win-x64
```
