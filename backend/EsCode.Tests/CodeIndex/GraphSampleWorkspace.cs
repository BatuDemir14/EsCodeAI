using EsCode.Domain.Entities;

namespace EsCode.Tests.CodeIndex;

/// <summary>
/// A two-root workspace for the graph tests: <c>api</c> (a layered TypeScript back end published as the
/// package <c>@shop/api</c>, plus a C# contract) and <c>mobil</c> (screens that use it through a package
/// import, a relative import that leaves the root and a C# type name).
/// </summary>
internal static class GraphSampleWorkspace
{
    public static Workspace WriteTo(string parent)
    {
        var api = Path.Combine(parent, "api");
        var mobil = Path.Combine(parent, "mobil");

        SampleProject.Write(api, "package.json", """{ "name": "@shop/api", "main": "dist/index.js" }""");
        SampleProject.Write(api, "src/index.ts", """
            export { PaymentClient } from './payments/paymentClient';
            """);
        SampleProject.Write(api, "src/payments/paymentClient.ts", """
            import { PaymentDto } from '../models/paymentDto';

            export class PaymentClient {
              pay(dto: PaymentDto): Promise<void> {
                return Promise.resolve();
              }
            }
            """);
        SampleProject.Write(api, "src/models/paymentDto.ts", """
            export interface PaymentDto {
              amount: number;
            }
            """);
        SampleProject.Write(api, "src/repositories/paymentRepository.ts", """
            import { PaymentDto } from '../models/paymentDto';

            export class PaymentRepository {
              save(dto: PaymentDto): void {}
            }
            """);
        SampleProject.Write(api, "src/services/paymentService.ts", """
            import { PaymentDto } from '../models/paymentDto';
            import { PaymentRepository } from '../repositories/paymentRepository';

            export class PaymentService {
              private readonly repository = new PaymentRepository();

              charge(dto: PaymentDto): void {
                this.repository.save(dto);
              }
            }
            """);
        SampleProject.Write(api, "src/controllers/paymentController.ts", """
            import { PaymentService } from '../services/paymentService';

            export class PaymentController {
              private readonly service = new PaymentService();

              post(amount: number): void {
                this.service.charge({ amount });
              }
            }
            """);
        SampleProject.Write(api, "src/controllers/paymentController.test.ts", """
            import { PaymentController } from './paymentController';

            export function paymentControllerTest(): void {
              new PaymentController().post(1);
            }
            """);
        SampleProject.Write(api, "Contracts/OrderContract.cs", """
            namespace Shop.Contracts;

            public sealed record OrderContract(int Id);
            """);

        SampleProject.Write(mobil, "src/screens/CheckoutScreen.tsx", """
            import { PaymentClient } from '@shop/api';
            import { PaymentDto } from '../../../api/src/models/paymentDto';

            export function CheckoutScreen() {
              const dto: PaymentDto = { amount: 5 };
              new PaymentClient().pay(dto);
              return <main>checkout</main>;
            }
            """);
        SampleProject.Write(mobil, "src/screens/OrderScreen.tsx", """
            import { PaymentClient } from '@shop/api/payments/paymentClient';

            export function OrderScreen() {
              return <main>{String(PaymentClient)}</main>;
            }
            """);
        SampleProject.Write(mobil, "src/odeme/odemeEkrani.tsx", """
            export class ÖdemeServisi {
              ödemeYap(): void {}
            }

            export function ÖdemeEkranı() {
              new ÖdemeServisi().ödemeYap();
              return <main>ödeme</main>;
            }
            """);
        SampleProject.Write(mobil, "Models/OrderView.cs", """
            namespace Shop.Mobile;

            public sealed class OrderView
            {
                public OrderContract? Contract { get; set; }
            }
            """);

        var workspace = new Workspace { Name = "shop" };
        workspace.AddRoot(api);
        workspace.AddRoot(mobil);
        return workspace;
    }
}
