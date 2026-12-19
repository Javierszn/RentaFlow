using RentaFlow.Domain;

namespace RentaFlow.Application;

public sealed class BillingCycle(IAppData data, IBusinessClock clock)
{
    public async Task<Result<BillingCycleView>> RunAsync(CancellationToken ct)
    {
        var today = clock.Today;
        var month = BillingMonth.From(today);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            var contracts = await data.ListAsync(data.Query<Contract>(true).Where(x =>
                x.Status == ContractStatus.Active || x.Status == ContractStatus.ExpiringSoon), ct);
            var chargedContracts = (await data.ListAsync(data.Query<RentCharge>().Where(x => x.BillingPeriod == month.FirstDay)
                .Select(x => x.ContractId), ct)).ToHashSet();
            var expiredUnits = new List<Guid>();
            var created = new List<RentCharge>();

            foreach (var contract in contracts)
            {
                if (contract.IsBillable(month) && chargedContracts.Add(contract.Id))
                {
                    var charge = new RentCharge(contract, month);
                    created.Add(charge);
                    data.Add(charge);
                }

                contract.UpdateStatus(today);
                if (contract.Status == ContractStatus.Expired)
                    expiredUnits.Add(contract.UnitId);
            }

            if (expiredUnits.Count > 0)
            {
                var units = await data.ListAsync(data.Query<Unit>(true).Where(x => expiredUnits.Contains(x.Id)), ct);
                foreach (var unit in units)
                    unit.Release();
            }

            var pending = await data.ListAsync(
                from charge in data.Query<RentCharge>(true)
                join contract in data.Query<Contract>() on charge.ContractId equals contract.Id
                where charge.Status == ChargeStatus.Pending && charge.DueDate < today
                select new { Charge = charge, contract.LateFeeType, contract.LateFeeValue }, ct);

            var overdue = 0;
            foreach (var item in pending)
            {
                var fee = LeaseTerms.CalculateLateFee(item.LateFeeType, item.LateFeeValue, item.Charge.BaseRentAmount);
                if (item.Charge.ApplyLateFee(fee, today) is null)
                    overdue++;
            }

            var contractsById = contracts.ToDictionary(x => x.Id);
            foreach (var charge in created.Where(x => x.DueDate < today))
            {
                var fee = contractsById[charge.ContractId].Terms.CalculateLateFee(charge.BaseRentAmount);
                if (charge.ApplyLateFee(fee, today) is null)
                    overdue++;
            }

            if (await data.TrySaveAsync(ct))
                return new BillingCycleView(month.ToString(), created.Count, overdue);

            data.ResetTracking();
            if (attempt < 2)
                await Task.Delay(TimeSpan.FromMilliseconds(40 * (attempt + 1)), ct);
        }

        return Error.ConcurrentWrite;
    }
}

