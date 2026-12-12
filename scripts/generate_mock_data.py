#!/usr/bin/env python3
"""
Generate 20,000-row realistic e-commerce reconciliation mock dataset (Douyin & Pinduoduo).
Outputs CSV files into ./mock_data/:
  - orders_20k.csv       (20,000 rows)
  - funds_20k.csv        (~20,150 rows, including cross-period orphan refunds)
  - ad_spend.csv         (SKU ad spend rows)
  - sku_costs.csv        (SKU unit cost & default shipping fee, intentionally omitting 2 SKUs)
"""
import csv
import os
import random
from datetime import datetime, timedelta

random.seed(42)

OUT_DIR = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "mock_data")
TOTAL_ORDERS = 20_000

SKUS = [
    # (sku_id, name, price, unit_cost, default_ship, ad_spend, is_loss_bestseller, missing_cost)
    ("SKU-1001", "冰丝防晒衣女款", 89.0, 28.0, 3.8, 12000.0, False, False),
    ("SKU-1002", "爆款网红拖鞋(引流亏损款)", 19.9, 14.5, 4.2, 68000.0, True, False),
    ("SKU-1003", "高腰瑜伽裤", 69.0, 22.0, 3.5, 9500.0, False, False),
    ("SKU-1004", "车载无线充支架", 59.0, 19.0, 3.5, 7200.0, False, False),
    ("SKU-1005", "纯棉短袖T恤(未录成本)", 49.0, 0.0, 3.5, 4100.0, False, True),
    ("SKU-1006", "便携榨汁杯", 79.0, 31.0, 4.5, 8400.0, False, False),
    ("SKU-1007", "宠物自动饮水机", 119.0, 46.0, 5.0, 6500.0, False, False),
    ("SKU-1008", "电动牙刷替换头(未录成本)", 29.9, 0.0, 3.0, 2200.0, False, True),
]


def main() -> None:
    os.makedirs(OUT_DIR, exist_ok=True)
    base_time = datetime(2026, 11, 1, 8, 0, 0)

    orders_path = os.path.join(OUT_DIR, "orders_20k.csv")
    funds_path = os.path.join(OUT_DIR, "funds_20k.csv")
    ads_path = os.path.join(OUT_DIR, "ad_spend.csv")
    costs_path = os.path.join(OUT_DIR, "sku_costs.csv")

    with open(orders_path, "w", newline="", encoding="utf-8-sig") as fo, \
         open(funds_path, "w", newline="", encoding="utf-8-sig") as ff:
        ow = csv.writer(fo)
        fw = csv.writer(ff)

        ow.writerow([
            "主订单编号", "商家编码", "商品名称", "来源平台", "商品数量",
            "订单应付金额", "买家实付", "订单状态", "售后状态",
            "快递单号", "下单时间", "发货时间", "发出运费"
        ])
        fw.writerow([
            "关联订单号", "动账类型", "收入金额", "支出金额", "平台佣金", "结算时间"
        ])

        for i in range(1, TOTAL_ORDERS + 1):
            sku_id, sku_name, price, _, ship_fee, _, is_loss_款, _ = random.choice(SKUS)
            platform = "抖店" if i % 2 == 0 else "拼多多"
            qty = 1 if random.random() < 0.85 else 2
            paid = round(price * qty, 2)
            order_time = base_time + timedelta(minutes=i * 2)
            order_id = f"{'DY' if platform == '抖店' else 'PDD'}202611{i:06d}"

            roll = random.random()
            if roll < 0.08:
                # 仅退款（未发货） -> 无快递单号、无发货时间
                order_status = "已关闭"
                after_sale = "仅退款成功"
                tracking = ""
                ship_time_str = ""
                settle_time = order_time + timedelta(hours=6)
                fw.writerow([order_id, "订单收款", paid, 0.0, 0.0, settle_time.strftime("%Y-%m-%d %H:%M:%S")])
                fw.writerow([order_id, "售前仅退款", 0.0, paid, 0.0, (settle_time + timedelta(hours=2)).strftime("%Y-%m-%d %H:%M:%S")])
            elif roll < (0.22 if is_loss_款 else 0.16):
                # 退货退款（已发货） -> 有快递单号与发货时间，照扣发出运费
                order_status = "交易关闭"
                after_sale = "退货退款成功"
                tracking = f"SF{1000000000 + i}"
                ship_time = order_time + timedelta(hours=12)
                ship_time_str = ship_time.strftime("%Y-%m-%d %H:%M:%S")
                is_cross = (i % 97 == 0)  # ~1% 跨期到次月结算退款
                refund_time = (datetime(2026, 12, 3, 10, 0, 0) + timedelta(minutes=i % 500)) if is_cross else (ship_time + timedelta(days=3))
                comm = round(paid * 0.02, 2)
                fw.writerow([order_id, "货款入账", paid, 0.0, comm, (ship_time + timedelta(days=1)).strftime("%Y-%m-%d %H:%M:%S")])
                fw.writerow([order_id, "退货退款支出", 0.0, paid, 0.0, refund_time.strftime("%Y-%m-%d %H:%M:%S")])
            else:
                # 正常成交
                order_status = "已完成"
                after_sale = "无售后"
                tracking = f"YT{2000000000 + i}"
                ship_time = order_time + timedelta(hours=10)
                ship_time_str = ship_time.strftime("%Y-%m-%d %H:%M:%S")
                settle_time = ship_time + timedelta(days=2)
                comm = round(paid * (0.05 if platform == "抖店" else 0.025), 2)
                fw.writerow([order_id, "货款结算", paid, 0.0, comm, settle_time.strftime("%Y-%m-%d %H:%M:%S")])

            ow.writerow([
                order_id, sku_id, sku_name, platform, qty,
                paid, paid, order_status, after_sale,
                tracking, order_time.strftime("%Y-%m-%d %H:%M:%S"), ship_time_str, ship_fee
            ])

        # 额外注入 120 笔跨期历史订单退款（资金表有退款，订单表无此订单）
        for j in range(1, 121):
            old_oid = f"DY202610OLD{j:04d}"
            fw.writerow([old_oid, "跨期售后退款", 0.0, round(random.uniform(29.0, 129.0), 2), 0.0, "2026-11-05 14:20:00"])

    with open(ads_path, "w", newline="", encoding="utf-8-sig") as fa:
        aw = csv.writer(fa)
        aw.writerow(["SKU编码", "推广计划", "消耗金额", "统计日期"])
        for sku_id, sku_name, _, _, _, ad_spend, _, _ in SKUS:
            aw.writerow([sku_id, f"{sku_name}-千川/多多场景", ad_spend, "2026-11-30"])

    with open(costs_path, "w", newline="", encoding="utf-8-sig") as fc:
        cw = csv.writer(fc)
        cw.writerow(["SKU编码", "SKU名称", "采购成本", "默认运费"])
        for sku_id, sku_name, _, unit_cost, default_ship, _, _, missing_cost in SKUS:
            if not missing_cost:
                cw.writerow([sku_id, sku_name, unit_cost, default_ship])

    print(f"已生成 20,000 行仿真测试账单到: {OUT_DIR}")


if __name__ == "__main__":
    main()
