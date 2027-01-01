package com.example.orders

import com.example.billing.Invoice

class Order(val cents: Int) {
    constructor() : this(0)

    fun invoice(): Invoice = Invoice(this)
}

fun total(orders: List<Order>): Int {
    var sum = 0
    for (order in orders) {
        if (order.cents > 0) sum = add(sum, order.cents)
    }
    return sum
}

private fun add(a: Int, b: Int): Int = a + b
