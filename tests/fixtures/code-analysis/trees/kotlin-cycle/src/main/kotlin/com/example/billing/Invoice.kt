package com.example.billing

import com.example.orders.Order

class Invoice(val order: Order) {
    val label: String
        get() = "invoice ${order.cents}"
}
