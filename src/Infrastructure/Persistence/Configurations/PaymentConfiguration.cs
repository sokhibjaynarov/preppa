using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Delivery;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Users;

namespace Oshpazim.Infrastructure.Persistence.Configurations;

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("payments", table =>
            table.HasCheckConstraint("ck_payments_amount_positive", "amount > 0"));
        builder.HasAlternateKey(payment => new { payment.Id, payment.CookId });
        builder.HasOne<Cook>().WithMany().HasForeignKey(payment => payment.CookId);
        builder.HasOne<CookCustomer>().WithMany()
            .HasForeignKey(payment => new { payment.CookCustomerId, payment.CookId })
            .HasPrincipalKey(customer => new { customer.Id, customer.CookId });
        builder.HasOne<CourierLink>().WithMany()
            .HasForeignKey(payment => new { payment.CourierLinkId, payment.CookId })
            .HasPrincipalKey(link => new { link.Id, link.CookId });
        builder.HasOne<User>().WithMany().HasForeignKey(payment => payment.CreatedBy);

        // Step 10: a repeated "To'lovni belgilash" (double tap, retry) finds the first payment instead of adding one.
        builder.HasIndex(payment => new { payment.CookId, payment.ClientRequestId })
            .IsUnique()
            .HasFilter("client_request_id IS NOT NULL");

        // The customer card's payment history, newest first.
        builder.HasIndex(payment => new { payment.CookCustomerId, payment.CreatedAt });
    }
}
