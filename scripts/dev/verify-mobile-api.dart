import 'dart:convert';
import 'dart:io';

import '../../apps/courier/lib/src/api.dart';
import '../../apps/customer/lib/src/api.dart';

void require(bool condition, String message) {
  if (!condition) throw StateError(message);
}

Future<void> main(List<String> arguments) async {
  if (arguments.isEmpty ||
      arguments.length > 2 ||
      (arguments.length == 2 && arguments.last != '--handoff')) {
    throw ArgumentError('Pass the mobile-runtime.json path [--handoff].');
  }
  final fixture = jsonDecode(
    await File(arguments.first).readAsString(),
  ) as Map<String, dynamic>;
  final base = Uri.parse(fixture['apiUrl'] as String);
  final customer = CustomerApi(baseUri: base);
  final courier = CourierApi(baseUri: base);
  final customerLogin = fixture['customer'] as Map<String, dynamic>;
  final courierLogin = fixture['courier'] as Map<String, dynamic>;
  try {
    final clientSession = await customer.login(
      customerLogin['loginName'] as String,
      customerLogin['password'] as String,
    );
    final driverSession = await courier.login(
      courierLogin['loginName'] as String,
      courierLogin['password'] as String,
    );
    await customer.verifyMe(clientSession.token);
    await courier.verifyMe(driverSession.token);
    final catalog = await customer.fetchCatalog(clientSession.token);
    final handset = catalog.firstWhere((item) => item.mediaIds.isNotEmpty);
    final asset = await customer.fetchMedia(
      clientSession.token,
      handset.skuId,
      handset.mediaIds.first,
    );
    require(asset.isNotEmpty, 'Expected protected media bytes.');
    final addresses = await customer.fetchAddresses(clientSession.token);
    final restaurant = catalog.firstWhere((item) => item.codEligible);
    final address = addresses.firstWhere(
      (item) =>
          item.roadDistanceKm != null &&
          item.roadDistanceKm! <= restaurant.codMaxRoadKm,
    );
    final quote = await customer.createQuote(
      clientSession.token,
      skuId: restaurant.skuId,
      deliveryAddressId: address.addressId,
      paymentMethod: 'cod',
    );
    final quoteId = quote['quoteId'] as String;
    require(quote['amount'] is String, 'Expected an exact server price.');
    final reservationKey = newIdempotencyKey('probe');
    final first = await customer.reserveCheckout(
      clientSession.token,
      quoteId,
      key: reservationKey,
    );
    final again = await customer.reserveCheckout(
      clientSession.token,
      quoteId,
      key: reservationKey,
    );
    require(
      first['holdExpiresAt'] == again['holdExpiresAt'],
      'Hold changed on replay.',
    );
    final confirmationKey = newIdempotencyKey('probe');
    await customer.confirmCod(
      clientSession.token,
      quoteId,
      key: confirmationKey,
    );
    await customer.confirmCod(
      clientSession.token,
      quoteId,
      key: confirmationKey,
    );
    final orders = await customer.fetchOrders(clientSession.token);
    require(
      orders.where((order) => order.orderId == quoteId).length == 1,
      'Expected one order after confirmation replay.',
    );
    final tasks = await courier.fetchOrders(driverSession.token);
    require(
      tasks.any((task) => task.orderId == fixture['orderId'] && !task.pickedUp),
      'Expected a pending assigned task.',
    );
    final messages = await courier.fetchMessages(driverSession.token);
    require(messages.isNotEmpty, 'Expected an operations message.');
    try {
      await courier.fetchOrders(clientSession.token);
      throw StateError('Customer session accessed courier tasks.');
    } on CourierApiException catch (error) {
      require(
        error.status == 403,
        'Expected the server to deny the customer role.',
      );
    }
    if (arguments.contains('--handoff')) {
      final assignedId = fixture['orderId'] as String;
      for (final (kind, proofField) in [
        ('pickup', 'pickupCode'),
        ('delivered', 'deliveryCode'),
      ]) {
        final key = newCourierKey('probe');
        for (var retry = 0; retry < 2; retry++) {
          await courier.recordHandoff(
            driverSession.token,
            orderId: assignedId,
            kind: kind,
            proofToken: fixture[proofField] as String,
            key: key,
          );
        }
      }
      final completed = (await courier.fetchOrders(driverSession.token))
          .singleWhere((task) => task.orderId == assignedId);
      final delivered = (await customer.fetchOrders(clientSession.token))
          .singleWhere((order) => order.orderId == assignedId);
      require(
        completed.delivered && completed.codCollected && delivered.delivered,
        'Courier and customer must see the same successful COD delivery.',
      );
      stdout.writeln('Handoff replay and customer delivery status verified.');
    }
    await customer.logout(clientSession.token);
    await courier.logout(driverSession.token);
    stdout.writeln(
      'Mobile API verified: catalog, media, COD replay, tasks, messages, role isolation.',
    );
  } finally {
    customer.close();
    courier.close();
  }
}
